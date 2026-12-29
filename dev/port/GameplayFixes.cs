using System;
using System.Collections.Generic;
using Cargo;
using Deck13HH.UI;
using Deck13HH.EventManagement;
using UnityEngine;
using UnityEngine.UI;

public static class GameplayFixes
{
#if PCNATIVE_CONVERTED
    private static string LanguageDirectory()
    {
        string folder = Environment.GetEnvironmentVariable("TRANSROAD_LOCALIZATION_DIR");
        return string.IsNullOrEmpty(folder) ? System.IO.Path.Combine(Application.dataPath, "Localization") : folder;
    }

    public static string LanguagePath(string original, string language)
    {
        if (string.IsNullOrEmpty(language) || language != System.IO.Path.GetFileName(language)) return original;
        string path = System.IO.Path.Combine(LanguageDirectory(), language + ".loca");
        return System.IO.File.Exists(path) ? path : original;
    }

    public static string StartupLanguage(string saved)
    {
        string selected = Environment.GetEnvironmentVariable("TRANSROAD_LANGUAGE");
        if (string.IsNullOrEmpty(selected)) return saved;
        if (selected == System.IO.Path.GetFileName(selected) &&
            System.IO.File.Exists(System.IO.Path.Combine(LanguageDirectory(), selected + ".loca"))) return selected;
        if (System.IO.File.Exists(System.IO.Path.Combine(LanguageDirectory(), "english.loca"))) return "english";
        return saved;
    }

    // The outer rows of the terrain use 32px placeholder maps. Keep the
    // coast geometry and show the unplayable area with the original map grid.
    private static void RestoreMapBorder()
    {
        var shader = Shader.Find("Unlit/Texture");
        if (!shader || !shader.isSupported) shader = Shader.Find("Legacy Shaders/Diffuse");
        if (!shader || !shader.isSupported) return;

        var tiles = new HashSet<Material>();
        foreach (var renderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            var material = renderer.sharedMaterial;
            if (!material || !material.name.StartsWith("USA_", StringComparison.Ordinal)) continue;
            if (!material.name.EndsWith("_y4_obj", StringComparison.Ordinal) &&
                !material.name.EndsWith("_y0_obj", StringComparison.Ordinal)) continue;
            var texture = material.mainTexture;
            if (texture && texture.width == 32 && texture.height == 32) tiles.Add(material);
        }
        if (tiles.Count == 0) return;

        const int size = 512;
        const int step = 32;
        var pixels = new Color32[size * size];
        var ground = new Color32(53, 74, 92, 255);
        var line = new Color32(88, 110, 128, 255);
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = x % step == 0 || y % step == 0 ? line : ground;

        var grid = new Texture2D(size, size, TextureFormat.RGBA32, true);
        grid.wrapMode = TextureWrapMode.Repeat;
        grid.SetPixels32(pixels);
        grid.Apply(true, true);
        foreach (var material in tiles)
        {
            material.shader = shader;
            material.mainTexture = grid;
            material.color = Color.white;
        }
        Debug.Log("converted player: map borders " + tiles.Count + " " + shader.name);
    }

    // The original vehicle shader uses packed paint, lighting and glass masks.
    // Decode the two field-machine atlases once for Unity's diffuse fallback.
    private static void RestoreVehiclePaint()
    {
        var shader = Shader.Find("Legacy Shaders/Diffuse");
        if (!shader || !shader.isSupported) return;
        var seen = new HashSet<Material>();
        foreach (var renderer in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            var material = renderer.sharedMaterial;
            if (!material || !seen.Add(material)) continue;
            bool tractor = material.name == "Seeder_Machine_01";
            if (!tractor && material.name != "Small_Passenger_Plane_02") continue;
            var source = material.mainTexture as Texture2D;
            if (!source) continue;
            var buffer = RenderTexture.GetTemporary(source.width, source.height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(source, buffer);
                RenderTexture.active = buffer;
                var decoded = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true);
                decoded.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0, false);
                var pixels = decoded.GetPixels32();
                for (int i = 0; i < pixels.Length; i++)
                {
                    var original = pixels[i];
                    int light = original.r;
                    int paint = original.g;
                    if (original.b >= 128)
                        pixels[i] = new Color32((byte)(light / 5), (byte)(light / 4), (byte)(light / 3), 255);
                    else if (tractor && paint >= 96)
                        pixels[i] = new Color32((byte)(light / 5), (byte)(light * 2 / 5), (byte)(light / 6), 255);
                    else if (tractor)
                        pixels[i] = new Color32((byte)(light / 2), (byte)(light / 2), (byte)(light / 2), 255);
                    else
                        pixels[i] = new Color32((byte)(light * 9 / 10), (byte)(light * 9 / 10), (byte)(light * 9 / 10), 255);
                }
                decoded.SetPixels32(pixels);
                decoded.Apply(true, true);
                material.shader = shader;
                material.mainTexture = decoded;
                material.color = Color.white;
                Debug.Log("converted player: decoded " + source.name);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(buffer);
            }
        }
    }

    // The original flight scene contains two emitters per agricultural aircraft.
    // converted player retains their transforms and spray texture, but not the old particle components.
    public static void RestoreSpray()
    {
        RestoreMapBorder();
        var aircraft = GameObject.Find("PesticidePlane");
        if (!aircraft) return;
        RestoreVehiclePaint();
        var textures = Resources.FindObjectsOfTypeAll<Texture2D>();
        var spray = Array.Find(textures, item => item.name == "Water_Spray_01");
        if (!spray) return;
        var shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
        if (!shader || !shader.isSupported) shader = Shader.Find("UI/Default");
        if (!shader || !shader.isSupported) return;
        var material = new Material(shader) { mainTexture = spray, renderQueue = 3000 };
        int emitters = 0;
        foreach (var nozzle in aircraft.GetComponentsInChildren<Transform>(true))
        {
            if (nozzle.name != "Pesticides_Left" && nozzle.name != "Pesticides_Right") continue;
            if (nozzle.GetComponent<ParticleSystem>()) continue;
            var particles = nozzle.gameObject.AddComponent<ParticleSystem>();
            particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = particles.main;
            main.loop = true;
            main.cullingMode = ParticleSystemCullingMode.Pause;
            main.duration = 5f;
            main.startLifetime = 3f;
            main.startSpeed = 15.39f;
            main.startSize = 10f;
            main.gravityModifier = 0.6f;
            main.scalingMode = ParticleSystemScalingMode.Local;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 200;
            var emission = particles.emission;
            emission.rateOverTime = 50f;
            var shape = particles.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 25f;
            shape.length = 5f;
            var velocity = particles.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.Local;
            velocity.x = 2f;
            velocity.y = 5f;
            velocity.z = 10f;
            var color = particles.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] {
                new GradientColorKey(new Color(0.88f, 0.92f, 0.79f), 0f),
                new GradientColorKey(Color.white, 1f)
            }, new[] {
                new GradientAlphaKey(0.35f, 0f), new GradientAlphaKey(0.28f, 0.441f),
                new GradientAlphaKey(0f, 0.997f)
            });
            color.color = gradient;
            var size = particles.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 2.4f));
            var renderer = particles.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            particles.Play();
            emitters++;
        }
        Debug.Log("converted player: restored " + emitters + " spray emitters");
    }

    // The arrival callback receives a full location, while CreateJobs accepts
    // individual client keys. Fill its existing filter with this city's clients
    // so the daily refresh continues to handle other locations.
    public static void CollectArrivalClients(TerrainManager terrain, string location, List<string> filter)
    {
        if (string.IsNullOrEmpty(location)) return;
        int delimiter = location.IndexOf('_');
        if (delimiter <= 0) return;
        string city = location.Substring(0, delimiter);
        foreach (var target in terrain.GetClientTargets(city))
        {
            if (target.GetCity() == city) filter.Add(target.GetFullName());
        }
    }

    // The old method ran the same predicate across the entire client database
    // for every city. Keep its original output list and city order.
    public static List<string> VisitedCities(DynamicDatabase db, TerrainManager terrain, List<string> result)
    {
        result.Clear();
        var clients = db.GetVisitedClients();
        foreach (string city in terrain.CityGameObjects.Keys)
        {
            foreach (var client in clients)
            {
                if (!client.FullName.Contains(city)) continue;
                result.Add(city);
                break;
            }
        }
        return result;
    }

    // During concurrent deliveries the ticker still signals every city discovery.
    // Avoid repeatedly interrupting the simulation with modal client windows.
    public static bool UseArrivalTicker(DynamicDatabase db)
    {
        if (db == null || Deck13HH.Timer.CurrentInGameSpeedIndex < 2) return false;
        int active = 0;
        foreach (var truck in db.GetTrucks(db.GetPlayerID()))
        {
            if (truck.ActiveJobID > 0 && ++active >= 8) return true;
        }
        return false;
    }

    // Unity's D3D display exposes a single virtual mode. Use the same dimensions
    // as the launcher, including the scaled modes reported by Core Graphics.
    public static List<string> MacDisplayModes()
    {
        var modes = new List<string>();
        var source = Environment.GetEnvironmentVariable("TRANSROAD_DISPLAY_MODES") ?? "";
        foreach (string value in source.Split(','))
        {
            string[] dimensions = value.Split('x');
            if (dimensions.Length != 2 || !int.TryParse(dimensions[0], out int w) ||
                !int.TryParse(dimensions[1], out int h) || w < 1 || h < 1) continue;
            if (!modes.Contains(value)) modes.Add(value);
        }
        var active = Screen.width + "x" + Screen.height;
        if (!modes.Contains(active)) modes.Add(active);
        return modes;
    }

    public static void SaveDisplay(OptionsManager options)
    {
        var size = options.CurrentScreenWidth + "x" + options.CurrentScreenHeight;
        if (!MacDisplayModes().Contains(size)) return;
        try
        {
            System.IO.File.WriteAllText(@"C:\users\wintomac\Documents\TransRoad\DisplayMode.txt", size);
        }
        catch (System.IO.IOException failure)
        {
            Debug.LogWarning("Cannot save display mode: " + failure.Message);
        }
    }

    public static void SetStartupDisplay(OptionsManager options)
    {
        var size = Environment.GetEnvironmentVariable("WINTOMAC_DESKTOP_SIZE");
        if (string.IsNullOrEmpty(size)) return;
        var parts = size.Split('x');
        if (parts.Length != 2 || !int.TryParse(parts[0], out int w) ||
            !int.TryParse(parts[1], out int h) || w <= 0 || h <= 0) return;
        options.CurrentScreenWidth = w;
        options.CurrentScreenHeight = h;
        Screen.SetResolution(w, h, Environment.GetEnvironmentVariable("WINTOMAC_FORCE_WINDOWED") != "1");
    }

    // The loaded campaign canvas also contains an independent full-screen
    // mask. Keep it inactive until MenuStory explicitly opens a story.
    public static void HideStoryBars()
    {
        var story = UnityEngine.Object.FindObjectOfType<MenuStory>(true);
        if (!story) return;
        var canvas = story.GetComponentInParent<Canvas>(true);
        if (!canvas || canvas.name != "MenuCampaign") return;
        var bars = canvas.transform.Find("WidescreenBars");
        if (!bars) return;
        story.widescreenBars = bars.gameObject;
        bars.gameObject.SetActive(false);
    }

    public static void SetMenuBehindOptions(MenuOptions options)
    {
        var menu = WindowManager.GetWindowByIdentifier("MenuMainScreen");
        if (menu == null || !menu.IsOpen) return;
        var panels = options.GetComponentInParent<Canvas>();
        var signs = UnityEngine.Object.FindObjectOfType<MainScreen>();
        if (!signs || !panels) return;
        var canvas = signs.GetComponentInParent<Canvas>();
        if (!canvas || canvas == panels) return;
        canvas.enabled = false;
    }

    public static void RestoreMenuSigns()
    {
        var menu = WindowManager.GetWindowByIdentifier("MenuMainScreen");
        if (menu == null || !menu.IsOpen) return;
        var signs = UnityEngine.Object.FindObjectOfType<MainScreen>();
        if (!signs) return;
        var canvas = signs.GetComponentInParent<Canvas>();
        if (canvas) canvas.enabled = true;
    }

    public static void SetOptionalEffect(Behaviour effect, bool enabled)
    {
        if (effect) effect.enabled = enabled;
    }

    public static Color InactiveLicense()
    {
        // Locked permits keep their muted appearance with enough contrast on navy.
        return new Color(0.55f, 0.65f, 0.72f, 0.86f);
    }
#endif

    // The Windows Mono shutdown path can block on an already detached worker.
    // Wait for the save writer only after Unity has accepted the quit request.
    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern void ExitProcess(uint code);

    public static void ConfigurePlayer(Action finishSave)
    {
#if PCNATIVE_CONVERTED
        // Keep incremental collection below the margin on a busy fleet
        // frame. Leave non-incremental players and smaller budgets alone.
        if (UnityEngine.Scripting.GarbageCollector.isIncremental &&
            UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds > 600000UL)
            UnityEngine.Scripting.GarbageCollector.incrementalTimeSliceNanoseconds = 600000UL;
#endif
        Application.quitting += () =>
        {
            finishSave();
            Debug.Log("converted player: save writer finished, closing game");
            ExitProcess(0);
        };
    }

    // The largest angle corresponds to the smallest cosine. Compute acos only once.
    public static float TruckCurve(List<Vector3> points, int index, int offset, int amount)
    {
        int start = index + offset;
        if (index <= Math.Abs(offset) || points.Count <= start + amount || amount < 2)
            return 0f;
        Vector3 first = points[start];
        Vector3 second = points[start + 1];
        float x = second.x - first.x;
        float z = second.z - first.z;
        float length = x * x + z * z;
        float minCosine = 1f;
        for (int i = start + 1; i < start + amount; ++i)
        {
            Vector3 next = points[i + 1];
            float dx = next.x - second.x;
            float dz = next.z - second.z;
            float nextLength = dx * dx + dz * dz;
            float product = length * nextLength;
            if (product >= 1e-30f)
            {
                float cosine = (x * dx + z * dz) / (float)Math.Sqrt(product);
                if (cosine < minCosine) minCosine = cosine;
            }
            second = next;
            x = dx;
            z = dz;
            length = nextLength;
        }
        if (minCosine >= 1f) return 0f;
        return Math.Min((float)Math.Acos(Math.Max(-1f, minCosine)) * Mathf.Rad2Deg * 0.2f, 29f);
    }

    public static void SetRaycasts(CanvasGroup group, bool active)
    {
        if (group.blocksRaycasts != active) group.blocksRaycasts = active;
    }

    // Each search walks the original client order. Keep duplicates when the same
    // import type occurs twice, and retain the game's reusable output buffer.
    public static List<Cargo.ERWaypointManagement.ERConnectionTarget> FindTargets(
        List<Cargo.ERWaypointManagement.ERConnectionTarget> all, List<string> types,
        List<Cargo.ERWaypointManagement.ERConnectionTarget> output)
    {
        output.Clear();
        for (int i = 0; i < all.Count; i++)
        {
            var target = all[i];
            string type = target.GetClientType();
            for (int j = 0; j < types.Count; j++)
                if (type == types[j]) output.Add(target);
        }
        return output;
    }

    // Only the nearest N destinations are eligible. Keep the original stable
    // ordering for ties, including the distance field and random draw.
    public static Cargo.ERWaypointManagement.ERConnectionTarget ChooseDestination(
        Cargo.ERWaypointManagement.ERConnectionTarget origin,
        List<Cargo.ERWaypointManagement.ERConnectionTarget> targets, int count,
        List<Cargo.ERWaypointManagement.ERConnectionTarget> selected)
    {
        selected.Clear();
        if (targets.Count == 0) return null;
        var start = origin.Target.position;
        for (int i = 0; i < targets.Count; i++)
        {
            var target = targets[i];
            var end = target.Target.position;
            float dx = start.x - end.x, dy = start.y - end.y, dz = start.z - end.z;
            float distance = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            target.Distance = distance;
            int index = selected.Count;
            while (index > 0 && distance < selected[index - 1].Distance) index--;
            if (index >= count) continue;
            if (selected.Count == count) selected.RemoveAt(count - 1);
            selected.Insert(index, target);
        }
        return selected.Count == 0 ? null : selected[UnityEngine.Random.Range(0, selected.Count)];
    }

    // The generator only adds offers during a batch. Rebuild the index at the
    // start of each batch so that save loading, cancellations and takeovers
    // are reflected before the first query.
    public sealed class OfferIndex
    {
        private readonly Dictionary<string, List<JobData>> byStart = new Dictionary<string, List<JobData>>();

        public OfferIndex(Dictionary<int, JobData> jobs)
        {
            foreach (var job in jobs.Values) Append(job);
        }

        public void Append(JobData job)
        {
            if (job.IsSpecialJob != 0 || job.Start == null) return;
            if (!byStart.TryGetValue(job.Start, out var group))
            {
                group = new List<JobData>();
                byStart.Add(job.Start, group);
            }
            group.Add(job);
        }

        public int Count(int player, string start, string item, bool recurring, bool freight)
        {
            if (start == null || !byStart.TryGetValue(start, out var group)) return 0;
            int count = 0;
            for (int i = 0; i < group.Count; i++)
            {
                var job = group[i];
                if (job.PlayerID == player && job.IsRecurringJob == recurring &&
                    (freight ? job.Freight : job.TrailerType) == item)
                    count++;
            }
            return count;
        }

        public int CountRoutes(int player, string start, string end, string trailer, bool recurring)
        {
            if (start == null || !byStart.TryGetValue(start, out var group)) return 0;
            int count = 0;
            for (int i = 0; i < group.Count; i++)
            {
                var job = group[i];
                if (job.PlayerID == player && job.IsRecurringJob == recurring &&
                    job.TrailerType == trailer && job.End.Contains(end))
                    count++;
            }
            return count;
        }
    }

    public static void RegisterOffer(OfferIndex index, JobData offer)
    {
        if (index != null) index.Append(offer);
    }

    // The fast path uses the original lane and segment rays. On a hit, the
    // original method still handles loading-zone and overtaking behavior.
    public static bool PossibleTraffic(List<Vector3> points, int index, int count,
                                       Transform truck, LayerMask mask)
    {
        if (count < 2 || index < 0 || index + count >= points.Count)
            return true;
        for (int i = index; i < index + count; i++)
        {
            if (Physics.Linecast(points[i], points[i + 1], mask)) return true;
        }
        return Physics.Raycast(truck.position, truck.right * -2f, 2f, mask);
    }

    // The weekly bills debit cash once per vehicle, driver or depot. The
    // callbacks still see each new cash balance. Only the sale value of the
    // same player's unchanged assets is reusable within one synchronous bill.
    private sealed class Bill
    {
        public Credits owner;
        public int player;
        public long assets;
    }

    [ThreadStatic] private static Bill bill;

    public static void BeginBill() { bill = new Bill(); }
    public static void EndBill() { bill = null; }

    public static long CompanyAssets(Credits credits, int player)
    {
        var scope = bill;
        if (scope != null && ReferenceEquals(scope.owner, credits) && scope.player == player)
            return scope.assets;
        long value = credits.GetFleetValue(player) + credits.GetDepotValue(player);
        if (scope != null)
        {
            scope.assets = value;
            scope.player = player;
            scope.owner = credits;
        }
        return value;
    }

    // City discoveries and weekly reports can arrive in bursts. Let the
    // counter handle them during fast simulation. A visible ticker refreshes
    // immediately and all notices remain in the game's normal history.
    public static bool CountRoutineNotice(NewstickerItemData item, DynamicDatabase db)
    {
        switch (item.NewsType)
        {
            case NewstickerManager.NewsType.NEW_CITY_VISITED:
            case NewstickerManager.NewsType.PROFIT_INFO:
            case NewstickerManager.NewsType.NEW_DRIVER_APPLICATIONS:
            case NewstickerManager.NewsType.FUEL_PRICE_CHANGED:
                return UseArrivalTicker(db);
            default:
                return false;
        }
    }

    // TMP 1.x lays out the full two-line date for every minute tick. Reuse
    // glyph quads already drawn by this label when only equal-width digits
    // changed. A different locale, font, layout or missing glyph falls back
    // to the ordinary setter. TMP still owns the mesh and the material.
    private sealed class Digit
    {
        public float advance, size, scale;
        public TMPro.FontStyles style;
        public TMPro.TMP_TextElement element;
        public readonly Vector3[] positions = new Vector3[4];
        public readonly Vector2[] uv = new Vector2[4];
        public readonly Vector2[] sdf = new Vector2[4];
    }
    private static readonly Digit[] digits = new Digit[10];
    private static TMPro.TMP_Text clockLabel;
    private static TMPro.TMP_FontAsset clockFont;
    private static Material clockMaterial;
    private static Rect clockRect;
    private static float clockScale;

    public static bool RefreshDigits(TMPro.TMP_Text label, string next)
    {
        if (!label || !label.isActiveAndEnabled || label.havePropertiesChanged ||
            label.isRightToLeftText || string.IsNullOrEmpty(next)) return false;
        string old = label.text;
        if (old == null || old.Length != next.Length || old == next) return false;
        var info = label.textInfo;
        if (info == null || info.characterCount != next.Length || info.materialCount < 1 ||
            info.meshInfo == null || info.characterInfo == null || info.characterCount > info.characterInfo.Length)
            return false;
        // The converted font can put all numerals into a fallback submesh.
        int slot = info.characterInfo[0].materialReferenceIndex;
        var font = info.characterInfo[0].fontAsset;
        var material = info.characterInfo[0].material;
        if (!font || !material || (uint)slot >= (uint)info.materialCount || slot >= info.meshInfo.Length)
            return false;
        var mesh = info.meshInfo[slot];
        if (!mesh.mesh || mesh.vertexCount == 0) return false;
        var size = label.rectTransform.rect;
        var scale = label.rectTransform.lossyScale.y;
        if (label != clockLabel || font != clockFont || material != clockMaterial ||
            size != clockRect || scale != clockScale)
        {
            Array.Clear(digits, 0, digits.Length);
            clockLabel = label;
            clockFont = font;
            clockMaterial = material;
            clockRect = size;
            clockScale = scale;
        }
        var chars = info.characterInfo;
        for (int i = 0; i < old.Length; i++)
        {
            int n = old[i] - '0';
            if ((uint)n >= 10) { if (old[i] != next[i]) return false; continue; }
            var c = chars[i];
            if (c.character != old[i] || !c.isVisible || c.fontAsset != clockFont ||
                c.materialReferenceIndex != slot || c.vertexIndex + 4 > mesh.vertexCount) return false;
            if (digits[n] != null) continue;
            var digit = new Digit { advance = c.xAdvance - c.origin, size = c.pointSize, scale = c.scale,
                                    style = c.style, element = c.textElement };
            var origin = new Vector3(c.origin, c.baseLine, 0f);
            for (int k = 0; k < 4; k++)
            {
                int v = c.vertexIndex + k;
                digit.positions[k] = mesh.vertices[v] - origin;
                digit.uv[k] = mesh.uvs0[v];
                digit.sdf[k] = mesh.uvs2[v];
            }
            digits[n] = digit;
        }
        for (int i = 0; i < next.Length; i++)
        {
            if (old[i] == next[i]) continue;
            int n = next[i] - '0';
            if ((uint)n >= 10 || digits[n] == null) return false;
            var d = digits[n];
            var c = chars[i];
            if (c.scale != d.scale || c.pointSize != d.size || c.style != d.style ||
                Mathf.Abs(c.xAdvance - c.origin - d.advance) > .001f) return false;
        }
        for (int i = 0; i < next.Length; i++)
        {
            if (old[i] == next[i]) continue;
            var digit = digits[next[i] - '0'];
            chars[i].character = next[i];
            chars[i].textElement = digit.element;
            var origin = new Vector3(chars[i].origin, chars[i].baseLine, 0f);
            for (int k = 0; k < 4; k++)
            {
                int v = chars[i].vertexIndex + k;
                mesh.vertices[v] = digit.positions[k] + origin;
                mesh.uvs0[v] = digit.uv[k];
                mesh.uvs2[v] = digit.sdf[k];
            }
        }
        label.UpdateVertexData(TMPro.TMP_VertexDataUpdateFlags.Vertices |
            TMPro.TMP_VertexDataUpdateFlags.Uv0 | TMPro.TMP_VertexDataUpdateFlags.Uv2);
        return true;
    }

    // Only the clock display needs a rate limit. The simulation clock and
    // keyboard input still advance on every frame.
    private static float nextClockUpdate;
    private static long lastMinute = -1;
    public static bool ClockChanged()
    {
        float now = Time.unscaledTime;
        if (now < nextClockUpdate) return false;
        nextClockUpdate = now + 0.1f;
        long minute = Deck13HH.Timer.CurrentDateTime.Ticks / TimeSpan.TicksPerMinute;
        if (minute == lastMinute) return false;
        lastMinute = minute;
        return true;
    }

    // Rebuilding the pooled rows can temporarily collapse a ScrollRect to height zero.
    public static float ScrollOffset(ScrollView view)
    {
        if (!view || !view.scrollRect || !view.scrollRect.content) return 0f;
        return view.scrollRect.content.anchoredPosition.y;
    }

    public static void RestoreOffset(ScrollView view, float offset)
    {
        if (!view || !view.scrollRect || !view.scrollRect.content) return;
        var scroll = view.scrollRect;
        var viewport = scroll.viewport ? scroll.viewport : (RectTransform)scroll.transform;
        var content = scroll.content;
        var pos = content.anchoredPosition;
        pos.y = Mathf.Clamp(offset, 0, Mathf.Max(0, content.rect.height - viewport.rect.height));
        content.anchoredPosition = pos;
    }

    public static void RefreshModels(TruckManager fleet, DynamicDatabase db, StaticDatabase data)
    {
        foreach (var truck in db.GetTrucks())
        {
            if (string.IsNullOrEmpty(truck.PrefabName)) continue;
            var model = data.GetTruckData(truck.PrefabName);
            if (model != null) truck.Modelname = model.Modelname;
        }
    }

    // The per-delivery labels can create new TMP submesh materials at runtime.
    // Use the supported map font for these transient labels, including their currency glyphs.
    private static TMPro.TextMeshProUGUI mapFont;
    public static void SetMapLabel(TMPro.TextMeshProUGUI label, string value)
    {
        if (!label) return;
        if (!label.fontSharedMaterial || !label.fontSharedMaterial.shader.isSupported)
        {
            if (!mapFont)
            {
                foreach (var city in UnityEngine.Object.FindObjectsOfType<UiIconCity>())
                {
                    var candidate = city.GetComponentInChildren<TMPro.TextMeshProUGUI>(true);
                    if (candidate && candidate.name == "LabelCityText" && candidate.font &&
                        candidate.fontSharedMaterial && candidate.fontSharedMaterial.shader.isSupported)
                    {
                        mapFont = candidate;
                        break;
                    }
                }
            }
            if (mapFont)
            {
                label.font = mapFont.font;
                label.fontSharedMaterial = mapFont.fontSharedMaterial;
                label.fontStyle = TMPro.FontStyles.Normal;
            }
        }
        label.text = value;
    }

    public static void RestoreDepots(TerrainManager terrain, DynamicDatabase db)
    {
        if (!terrain || !db || db.GetPlayer() == null) return;
        foreach (var depot in db.GetDepotDataOfPlayer(db.GetPlayerID(), true, true))
        {
            if (depot.IsInHQ) continue;
            var marker = terrain.GetUiIconOfTruckDepot(depot.FullLocation);
            if (!marker || !marker.UiIcon) continue;
            var icon = marker.UiIcon.GetComponent<UiIconHqDepot>();
            if (!icon) continue;
            icon.ActivateUiIcon(true);
            icon.DisableDepotFadingForPlayer();
            icon.forceUpdate = 2;
            icon.Refresh();
        }
    }

    public static void RepaintFleet(TruckManager fleet, DynamicDatabase db)
    {
        var owner = db.GetPlayer();
        if (owner == null) return;
        foreach (var truck in db.GetTrucks(owner.PlayerID))
        {
            var obj = fleet.GetSpawnedTruck(truck.ID);
            if (!obj) continue;
            var controller = obj.GetComponent<TruckController>();
            if (!controller) continue;
            controller.InitOwnerPlayerID(truck.ID);
            controller.SetColors(owner.TruckColorPrimary, owner.TruckColorSecondary);
            // The game indexes its logo materials by the one-based player ID minus one.
            int logoIndex = owner.PlayerID - 1;
            if (logoIndex >= 0 && logoIndex < fleet.companyLogoMaterials.Count && controller.companyLogo)
                controller.SetCompanyLogo(fleet.companyLogoMaterials[logoIndex]);
        }
    }

    public static bool PreviousTakeover(StaticCampaignQuests quest, DynamicDatabase db, StaticDatabase data)
    {
        if (quest == null || quest.ToCount != "Enemy" || quest.ToCountType1 != "Takeover") return false;
        var company = data.GetCampaignEnemyCompanyData(quest.Count1);
        if (company == null) return false;
        int id = db.GetPlayerIDbyCompanyNameID(company.NameID);
        if (id <= 0 || !db.EnemyTakeoverDataExists(id)) return false;
        var sale = db.GetEnemyTakeoverData(id);
        if (sale == null || sale.playerID != id || sale.status == "Failed") return false;
        if (quest.ToCountType2 == "Accepted")
            return sale.status == "Accepted" || sale.paidRate > 0 || sale.alreadyPaid > 0;
        if (quest.ToCountType2 != "Rate") return false;
        return sale.paidRate >= quest.Count2;
    }

    public static void RepairShop(TruckManager manager, DynamicDatabase db, TerrainManager terrain, int id)
    {
        var shop = db.GetTruckShopData(id);
        if (shop == null) return;
        var target = terrain.GetTruckShopTarget(id);
        if (!target) return;
        string location = target.GetFullName();
        var active = shop.TrucksInMaintenanceSlot;
        var waiting = shop.TrucksInMaintenanceWaitingSlot;
        var seen = new HashSet<int>();
        for (int i = 0; i < active.Count;)
        {
            int number = active[i];
            var truck = db.GetTruck(number);
            if (truck == null || truck.CurrentLocation != location || !truck.MaintenanceRunning || !seen.Add(number))
            {
                active.RemoveAt(i);
                continue;
            }
            i++;
        }
        for (int i = 0; i < waiting.Count;)
        {
            int number = waiting[i];
            var truck = db.GetTruck(number);
            if (truck == null || truck.CurrentLocation != location || !seen.Add(number))
            {
                waiting.RemoveAt(i);
                continue;
            }
            i++;
        }
    }

    public static void RestoreShops(TruckManager manager, DynamicDatabase db, TerrainManager terrain)
    {
        foreach (var shop in db.GetTruckShopData())
        {
            RepairShop(manager, db, terrain, shop.Id);
            if (shop.TrucksInMaintenanceWaitingSlot.Count > 0)
                manager.StartTruckMaintenanceInTruckShop(shop.Id);
        }
        manager.TruckMaintenanceInTruckShopEnded();
        manager.TruckMaintenanceInDepotEnded();
    }

    public static bool StayInCity(TruckController controller, TruckData truck, DynamicDatabase db, TerrainManager terrain)
    {
        if (truck == null || truck.PlayerID != db.GetPlayerID() || truck.LoadedLoads != 0 ||
            truck.MaintenanceRunning || truck.StartMaintenanceAtDestination || truck.IsInTakeover ||
            truck.DestinationLocation != "None" || truck.StopoverDestinationLocation != "None" ||
            !terrain.CheckIfClient(truck.CurrentLocation)) return false;
        if (truck.ActiveJobID > 0 && db.GetJob(truck.ActiveJobID) != null) return false;
        var schedule = db.GetSchedule(truck.ActiveScheduleNo);
        if (schedule != null && schedule.JobIDs.Count > 0) return false;
        if (truck.ActiveScheduleNo > 0)
        {
            if (schedule != null) db.DeleteTruckFromSchedule(truck.ActiveScheduleNo, truck.ID);
            db.SetTruckActiveScheduleNo(truck.ID, 0);
            truck.ActiveScheduleNo = 0;
        }
        truck.ActiveJobID = 0;
        truck.JobStackIdx = 0;
        truck.IsInDepot = false;
        truck.IsInCity = true;
        if (truck.DriverID > 0) db.SetDriverAsDriving(truck.DriverID, false);
        db.UpdateTruck(truck, false);
        controller.ClearLineRenderer();
        if (!truck.IsAtLoadingZone) controller.ShowUiIcon();
        return true;
    }

    public static void EndLoading(MoveOnPath motion, DynamicDatabase db, bool waiting)
    {
        if (waiting || !motion || !db) return;
        var truck = db.GetTruck(motion.TruckID);
        if (truck == null || !truck.IsAtLoadingZone || truck.ActiveJobID != 0 ||
            truck.DestinationLocation != "None" || truck.LoadedLoads != 0) return;
        truck.IsAtLoadingZone = false;
        db.UpdateTruck(truck, false);
    }

    public static void RestoreIdleTrucks(TruckManager fleet, DynamicDatabase db, TerrainManager terrain)
    {
        foreach (var truck in db.GetTrucks(db.GetPlayerID()))
        {
            if (!truck.IsAtLoadingZone || truck.ActiveJobID != 0 || !terrain.CheckIfClient(truck.CurrentLocation)) continue;
            var obj = fleet.GetSpawnedTruck(truck.ID);
            if (!obj) continue;
            var motion = obj.GetComponent<MoveOnPath>();
            if (!motion || motion.MoveNow || motion.IsWaitingForAnimationFinish) continue;
            var client = db.GetClient(truck.CurrentLocation);
            if (client != null) client.TrucksAtLoadingZone.Remove(truck.ID);
            EndLoading(motion, db, false);
        }
    }

    public static bool CanDispatch(TruckData truck, DynamicDatabase db, TruckManager fleet)
    {
        if (truck == null || truck.PlayerID != db.GetPlayerID() || truck.LoadedLoads != 0 ||
            truck.ActiveJobID != 0 || truck.ActiveScheduleNo != 0 || truck.DriverID <= 0 ||
            truck.MaintenanceRunning || truck.HasBreakDown || truck.IsInTakeover ||
            truck.StartMaintenanceAtDestination || truck.IsAtLoadingZone ||
            truck.DestinationLocation != "None" || truck.StopoverDestinationLocation != "None") return false;
        var driver = db.GetDriver(truck.DriverID);
        if (driver == null || driver.HasQuit || driver.IsInTraining) return false;
        var obj = fleet.GetSpawnedTruck(truck.ID);
        if (!obj) return false;
        var motion = obj.GetComponent<MoveOnPath>();
        return motion && !motion.MoveNow && !motion.IsWaitingForAnimationFinish;
    }

    public static bool SendEmpty(TruckData truck, DynamicDatabase db, TruckManager fleet, TerrainManager terrain, string location)
    {
        if (!CanDispatch(truck, db, fleet) || !terrain.CheckIfClient(location) || !terrain.GetClientTarget(location)) return false;
        var target = db.GetClient(location);
        if (target == null || target.GetCity() == truck.GetCurrentLocationCity()) return false;
        truck.DestinationLocation = location;
        db.UpdateTruck(truck, false);
        EventManager.SendEvent(fleet, GameEventType.START_TRUCK, new object[] { truck.ID });
        return true;
    }

    public static bool NeedsTimedLoading(LoadingZone zone)
    {
        if (zone.IsPlaying) return true;
        foreach (var animator in zone.GetComponentsInChildren<Animator>(true))
            if (animator.enabled && animator.runtimeAnimatorController) return false;
        return true;
    }
    // The depot tabs populate their rows on several successive frames.
    private static readonly Dictionary<ScrollView, float> depotOffsets = new Dictionary<ScrollView, float>();

    public static void BeginDepotList(ScrollView view)
    {
        depotOffsets[view] = ScrollOffset(view);
        view.ClearPool();
    }

    public static void EndDepotList(ScrollView view)
    {
        view.UpdateContent();
        float position;
        if (!depotOffsets.TryGetValue(view, out position)) return;
        depotOffsets.Remove(view);
        RestoreOffset(view, position);
    }

    public static void RefreshDispatch(MenuInfoWindowTruck menu, DynamicDatabase db, TruckManager fleet, TerrainManager terrain)
    {
        if (!menu || !menu.cameraDeselected || !menu.cameraDeselected.transform.parent) return;
        var panel = menu.GetComponent<EmptyTripPanel>();
        if (!panel) panel = menu.gameObject.AddComponent<EmptyTripPanel>();
        panel.Bind(menu, db, fleet, terrain);
    }
}

public sealed class EmptyTripPanel : MonoBehaviour
{
    private MenuInfoWindowTruck menu;
    private DynamicDatabase db;
    private TruckManager fleet;
    private TerrainManager terrain;
    private TMPro.TextMeshProUGUI template;
    private Button launch;
    private RectTransform overlay;
    private Canvas popup;
    private readonly List<ClientData> cities = new List<ClientData>();
    private readonly List<Button> rows = new List<Button>();
    private int page;
    private int truckId;
    private float nextCheck;
    private bool german;

    private static RectTransform Box(Transform parent, string name, float x, float y, float width, float height)
    {
        var box = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        box.SetParent(parent, false);
        box.anchorMin = box.anchorMax = new Vector2(.5f, .5f);
        box.sizeDelta = new Vector2(width, height);
        box.anchoredPosition = new Vector2(x, y);
        return box;
    }

    private Button Action(Transform parent, string title, float x, float y, float width, float height, UnityEngine.Events.UnityAction click)
    {
        var rect = Box(parent, title, x, y, width, height);
        var background = rect.gameObject.AddComponent<Image>();
        background.color = new Color(.07f, .30f, .43f);
        var button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        button.onClick.AddListener(click);
        var label = Box(rect, "Label", 0, 0, width - 8, height).gameObject.AddComponent<TMPro.TextMeshProUGUI>();
        label.font = template.font;
        label.fontSharedMaterial = template.fontSharedMaterial;
        label.fontSize = 21;
        label.alignment = TMPro.TextAlignmentOptions.Center;
        label.text = title;
        label.color = Color.white;
        label.raycastTarget = false;
        return button;
    }

    public void Bind(MenuInfoWindowTruck owner, DynamicDatabase database, TruckManager trucks, TerrainManager map)
    {
        menu = owner;
        db = database;
        fleet = trucks;
        terrain = map;
        if (truckId != menu.TruckID) Close();
        truckId = menu.TruckID;
        if (!launch)
        {
            template = menu.GetComponentInChildren<TMPro.TextMeshProUGUI>(true);
            if (!template || !template.font) return;
            german = System.Globalization.CultureInfo.CurrentCulture.TwoLetterISOLanguageName == "de";
            var camera = (RectTransform)menu.cameraDeselected.transform;
            launch = Action(camera.parent, german ? "Leerfahrt" : "Empty trip", 0, 0, 155, 44, Open);
            var position = (RectTransform)launch.transform;
            position.anchorMin = camera.anchorMin;
            position.anchorMax = camera.anchorMax;
            position.anchoredPosition = camera.anchoredPosition + new Vector2(-135, 0);
        }
        Check();
    }

    private void Check()
    {
        if (!db || !fleet || !launch) return;
        bool canDrive = GameplayFixes.CanDispatch(db.GetTruck(truckId), db, fleet);
        launch.gameObject.SetActive(canDrive);
        if (!canDrive) Close();
        nextCheck = Time.realtimeSinceStartup + .5f;
    }

    private void Update()
    {
        if (Time.realtimeSinceStartup >= nextCheck) Check();
        if (overlay && Input.GetKeyDown(KeyCode.Escape)) Close();
    }

    private void OnDisable()
    {
        Close();
        if (launch) launch.gameObject.SetActive(false);
    }

    private void OnEnable()
    {
        if (launch) Check();
    }

    private void OnDestroy() { Close(); }

    private void Close()
    {
        if (popup) Destroy(popup.gameObject);
        popup = null;
        overlay = null;
        rows.Clear();
    }

    public void Open()
    {
        if (overlay) return;
        var truck = db.GetTruck(truckId);
        if (!GameplayFixes.CanDispatch(truck, db, fleet)) return;
        var canvas = menu.GetComponentInParent<Canvas>();
        if (!canvas) return;
        cities.Clear();
        var seen = new HashSet<string>();
        foreach (var client in db.GetClients())
        {
            string city = client.GetCity();
            if (city != truck.GetCurrentLocationCity() && terrain.GetClientTarget(client.FullName) && seen.Add(city))
                cities.Add(client);
        }
        cities.Sort((a, b) => string.Compare(a.GetCity(), b.GetCity(), StringComparison.Ordinal));
        var root = new GameObject("Empty trip", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        popup = root.GetComponent<Canvas>();
        popup.renderMode = RenderMode.ScreenSpaceOverlay;
        popup.sortingOrder = 5000;
        var scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = .5f;
        overlay = Box(root.transform, "Destination list", 0, 0, 500, 568);
        var backdrop = overlay.gameObject.AddComponent<Image>();
        backdrop.color = new Color(.064f, .12f, .18f, .99f);
        var title = Box(overlay, "Destination", 0, 246, 450, 48).gameObject.AddComponent<TMPro.TextMeshProUGUI>();
        title.font = template.font;
        title.fontSharedMaterial = template.fontSharedMaterial;
        title.fontSize = 26;
        title.alignment = TMPro.TextAlignmentOptions.Center;
        title.text = german ? "Leerfahrt nach …" : "Drive empty to …";
        for (int i = 0; i < 9; i++)
        {
            int row = i;
            rows.Add(Action(overlay, "", 0, 193 - i * 47, 450, 41, () => Choose(row)));
        }
        Action(overlay, "<", -188, -246, 74, 42, () => Page(-1));
        Action(overlay, german ? "Abbrechen" : "Cancel", 0, -246, 206, 42, Close);
        Action(overlay, ">", 188, -246, 74, 42, () => Page(1));
        page = 0;
        Page(0);
    }

    private void Page(int step)
    {
        page = Mathf.Clamp(page + step, 0, (cities.Count - 1) / rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            int index = page * rows.Count + i;
            rows[i].gameObject.SetActive(index < cities.Count);
            if (index < cities.Count)
                rows[i].GetComponentInChildren<TMPro.TextMeshProUGUI>().text = LocaLabels.GetCityLoca(cities[index].GetCity());
        }
    }

    private void Choose(int row)
    {
        var city = cities[page * rows.Count + row];
        if (GameplayFixes.SendEmpty(db.GetTruck(truckId), db, fleet, terrain, city.FullName))
        {
            Close();
            Check();
        }
    }
}
