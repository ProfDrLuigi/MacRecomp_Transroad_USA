using System;
using System.Collections;
using System.Collections.Generic;
using Cargo;
using Deck13HH.UI;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// Presentation and timing for the converted player. Game events remain in Cargo.
public static class ConvertedPresentation
{
    private static ThreadPriority savedPriority;
    private static bool loading;

    public static void BeginLoading()
    {
        Debug.Log("converted player dispatcher enabled: " + ConvertedDispatcher.Enabled);
        if (loading) return;
        loading = true;
        SceneManager.sceneLoaded -= CameraSceneLoaded;
        if (!BindOverlay()) SceneManager.sceneLoaded += CameraSceneLoaded;
        savedPriority = Application.backgroundLoadingPriority;
        Application.backgroundLoadingPriority = ThreadPriority.High;
    }

    // The title camera uses one alpha-blended BlackFade texture. Its old
    // five-mode image effect has no compatible pass in this player. Draw
    // the same texture only when the game requests a nonzero intensity.
    private static void CameraSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (BindOverlay()) SceneManager.sceneLoaded -= CameraSceneLoaded;
    }

    private static bool BindOverlay()
    {
        // PostEffectsBase checks the obsolete shader in Start. Bind as soon
        // as the camera scene loads, before the first render callback.
        foreach (var source in Object.FindObjectsByType<UnityStandardAssets.ImageEffects.ScreenOverlay>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!source.texture || source.texture.name != "BlackFade" ||
                source.blendMode != UnityStandardAssets.ImageEffects.ScreenOverlay.OverlayBlendMode.AlphaBlend ||
                !source.overlayShader || source.overlayShader.isSupported) continue;
            source.enabled = false;
            if (!source.GetComponent<CameraFade>())
                source.gameObject.AddComponent<CameraFade>().source = source;
            return true;
        }
        return false;
    }

    private sealed class CameraFade : MonoBehaviour
    {
        public UnityStandardAssets.ImageEffects.ScreenOverlay source;
        private void OnPostRender()
        {
            if (!source || !source.texture || source.intensity <= 0) return;
            GL.PushMatrix();
            try
            {
                GL.LoadPixelMatrix(0, 1, 1, 0);
                Graphics.DrawTexture(new Rect(0, 0, 1, 1), source.texture, new Rect(0, 0, 1, 1),
                    0, 0, 0, 0, new Color(.5f, .5f, .5f, Mathf.Clamp01(source.intensity) * .5f));
            }
            finally { GL.PopMatrix(); }
        }
    }

    private static Transform CompanyTarget()
    {
        var anchor = GameObject.FindWithTag("CameraCreateCompanyPlayerTarget");
        if (!anchor) return null;
        var target = anchor.GetComponent<TerrainCreateCompanyPlayerTargetHandler>();
        return target && target.createCompanyPlayerTarget ? target.createCompanyPlayerTarget : anchor.transform;
    }

    private sealed class SignTip : MonoBehaviour, UnityEngine.EventSystems.IPointerEnterHandler,
        UnityEngine.EventSystems.IPointerExitHandler
    {
        public GameObject tip;
        public void OnPointerEnter(UnityEngine.EventSystems.PointerEventData e) { if (tip) tip.SetActive(true); }
        public void OnPointerExit(UnityEngine.EventSystems.PointerEventData e) { if (tip) tip.SetActive(false); }
        private void OnDisable() { if (tip) tip.SetActive(false); }
    }

    private sealed class SignMotion : MonoBehaviour
    {
        public Transform first, second;
        public Camera cameraView;
        public Vector3 start, end;
        public Quaternion rotation, endRotation;
        public bool moving;

        public void Select(bool modes, bool animate)
        {
            if (moving && animate) return;
            StopAllCoroutines();
            moving = false;
            if (animate) StartCoroutine(Travel(modes));
            else SetPosition(modes ? 1f : 0f);
        }

        private void SetPosition(float t)
        {
            first.gameObject.SetActive(t < .5f);
            second.gameObject.SetActive(t >= .5f);
            var active = t < .5f ? first : second;
            float size = Mathf.Abs(t * 2f - 1f);
            active.localScale = new Vector3(size, size, 1);
            second.localPosition = first.localPosition;
            if (cameraView)
                cameraView.transform.SetPositionAndRotation(Vector3.Lerp(start, end, t),
                    Quaternion.Slerp(rotation, endRotation, t));
        }

        private IEnumerator Travel(bool modes)
        {
            moving = true;
            float began = Time.unscaledTime;
            while (Time.unscaledTime - began < .85f)
            {
                float t = Mathf.SmoothStep(0, 1, (Time.unscaledTime - began) / .85f);
                SetPosition(modes ? t : 1 - t);
                yield return null;
            }
            SetPosition(modes ? 1f : 0f);
            moving = false;
        }
    }

    private static SignMotion Signs(MainScreen screen)
    {
        var motion = screen.GetComponent<SignMotion>();
        if (motion) return motion;
        motion = screen.gameObject.AddComponent<SignMotion>();
        motion.first = screen.transform.Find("SignMainScreen");
        motion.second = screen.transform.Find("SignGameModes");
        foreach (Transform button in motion.second)
        {
            var tooltip = button.Find("Mask/Tooltip");
            if (!tooltip) continue;
            tooltip.gameObject.SetActive(false);
            button.gameObject.AddComponent<SignTip>().tip = tooltip.gameObject;
        }
        motion.cameraView = Camera.main;
        var rts = motion.cameraView.GetComponent<Deck13HH.RTSCamera>();
        var home = rts && rts.mainScreenTarget ? rts.mainScreenTarget : motion.cameraView.transform;
        var company = CompanyTarget();
        motion.start = home.position;
        motion.rotation = home.rotation;
        motion.end = company ? Vector3.Lerp(home.position, company.position, .96f) + Vector3.up * 11f : home.position;
        motion.endRotation = company ? Quaternion.Euler(2f, company.eulerAngles.y, 0) : home.rotation;
        return motion;
    }

    public static void ResetSigns(MainScreen screen, int step)
    {
        var motion = Signs(screen);
        motion.cameraView.fieldOfView = 60;
        motion.Select(step == 1, false);
    }

    public static void NewGame(MainScreen screen) => Signs(screen).Select(true, true);
    public static void MainMenu(MainScreen screen) => Signs(screen).Select(false, true);

    public static void HideCampaignMenu(MainScreen screen)
    {
        // The old exit animation no longer removes the signs in this player.
        screen.gameObject.SetActive(false);
    }

    public static void StoryButton(MenuStory story)
    {
        // Keep a single continue action when the story window reopens.
        var button = story.labelButtonText ? story.labelButtonText.GetComponentInParent<Button>() : null;
        if (!button || button.name != "ButtonContinue") return;
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(story.OnButtonPressed);
    }

    public static void Company(MenuCreateCompany company)
    {
        var menu = WindowManager.GetWindowByIdentifier("MenuMainScreen");
        if (menu && menu.IsOpen)
        {
            var screen = menu.GetComponent<MainScreen>();
            if (screen) screen.OnAnimationSignsUpwardEnd();
            else WindowManager.CloseWindow("MenuMainScreen");
            menu.gameObject.SetActive(false);
        }
        var target = CompanyTarget();
        var cam = Camera.main;
        if (!target || !cam) return;
        // Cargo re-enables its flyover animator in OnWindowOpen. Finish that
        // handoff before positioning the preview, or the next frame resets it.
        var flyover = cam.GetComponent<Animator>();
        if (flyover) flyover.enabled = false;
        WorldCompat.SetupCamera();
        cam.transform.SetPositionAndRotation(target.position, Quaternion.Euler(7f, target.eulerAngles.y, 0));
        cam.fieldOfView = 49;
        var truck = GameObject.Find("CreateCompanyPlayerTruck");
        if (truck) PrepareTruck(truck);
    }

    public static void Choices(MenuStartChoicesConcessions screen)
    {
        var welcome = screen.transform.Find("GroupWelcomeText");
        var cards = screen.transform.Find("GroupChooseConcession");
        if (welcome && cards) screen.StartCoroutine(Reveal(welcome, cards));
    }

    public static void Balancing(MenuCustomizeBalancing screen)
    {
        var content = screen.transform.Find("Window_turquoise/Content");
        if (!content) return;
        var welcome = content.Find("GroupWelcomeText");
        var settings = content.Find("GroupContentBlocks");
        if (welcome && settings) screen.StartCoroutine(Reveal(welcome, settings));
    }

    private static CanvasGroup FadeGroup(Transform target)
    {
        return target.GetComponent<CanvasGroup>() ?? target.gameObject.AddComponent<CanvasGroup>();
    }

    private static IEnumerator Reveal(Transform banner, Transform choices)
    {
        var title = FadeGroup(banner);
        var cards = FadeGroup(choices);
        cards.interactable = cards.blocksRaycasts = false;
        cards.alpha = 0;
        choices.gameObject.SetActive(false);
        banner.gameObject.SetActive(true);
        title.alpha = 1;
        yield return null;
        yield return new WaitForSecondsRealtime(1.05f);
        float start = Time.unscaledTime;
        while (Time.unscaledTime - start < .25f)
        {
            title.alpha = 1f - (Time.unscaledTime - start) * 4f;
            yield return null;
        }
        banner.gameObject.SetActive(false);
        choices.gameObject.SetActive(true);
        start = Time.unscaledTime;
        while (Time.unscaledTime - start < .3f)
        {
            cards.alpha = (Time.unscaledTime - start) / .3f;
            yield return null;
        }
        cards.alpha = 1;
        cards.interactable = cards.blocksRaycasts = true;
    }

    // Only the original player's HQ placement arms the game's one-shot rank
    // check. Leave its city validation, progression, rewards and tutorials intact.
    public static void BuildOffice(WindowHandler handler) => FindOffice(handler, true);
    public static void RestoreOffice(WindowHandler handler) => FindOffice(handler, false);

    private static void FindOffice(WindowHandler handler, bool build)
    {
        var db = Object.FindObjectOfType<DynamicDatabase>();
        var player = db ? db.GetPlayer() : null;
        if (player == null || string.IsNullOrEmpty(player.MainOffice)) return;
        foreach (var office in Object.FindObjectsOfType<HqBuildingAnimationEvents>())
        {
            if (!player.MainOffice.StartsWith(office.city.ToString() + "_", StringComparison.Ordinal)) continue;
            handler.StartCoroutine(CompleteOffice(office, db, player, build));
            break;
        }
    }

    private static IEnumerator CompleteOffice(HqBuildingAnimationEvents office, DynamicDatabase db, PlayerData owner, bool build)
    {
        yield return null;
        while (WorldCompat.WaitingForRoutes()) yield return null;
        if (!office || !db || db.GetPlayer() != owner) yield break;
        // A stationary camera caches the empty view from the route screen.
        // Wait for the first city render before testing Renderer.isVisible.
        if (build)
        {
            yield return null;
            yield return new WaitForEndOfFrame();
            if (!office || !db || db.GetPlayer() != owner) yield break;
            var terrain = Object.FindObjectOfType<TerrainManager>();
            if (terrain && terrain.AllUiIcons != null)
                foreach (var icon in terrain.AllUiIcons)
                    if (icon && (icon.transform.position - office.transform.position).sqrMagnitude < 500 * 500)
                        icon.UpdateIconPosition(true);
        }
        var site = office.transform;
        var building = site.Find("root/headquarter_building");
        var fence = site.Find("root/headquarter_fence");
        var work = site.Find("ConstructionSite_Ground");
        var ground = site.Find("Headquarter_Level_01_Ground");
        if (work) work.gameObject.SetActive(false);
        if (ground) ground.gameObject.SetActive(true);
        for (int i = 1; i <= 3; i++)
        {
            var panel = site.Find("root/constructionSite_fence_0" + i);
            if (panel) panel.gameObject.SetActive(false);
        }
        // Headquarter_idle_above_Level_01..03 all use this same local
        // pose. The buried model starts tilted and laterally displaced.
        // Keep the road connection's own orientation and the mesh pivot.
        var final = new Vector3(-2.24197f, 0f, -7.128739f);
        var buried = building ? building.localPosition : Vector3.zero;
        var tilt = building ? building.localRotation : Quaternion.identity;
        var fenceStart = fence ? fence.localPosition : Vector3.zero;
        var fenceEnd = new Vector3(fenceStart.x, 0f, fenceStart.z);
        float start = Time.unscaledTime;
        const float buildSeconds = 6f;
        while (build && Time.unscaledTime - start < buildSeconds)
        {
            float t = Mathf.SmoothStep(0, 1, (Time.unscaledTime - start) / buildSeconds);
            if (building)
                building.SetLocalPositionAndRotation(Vector3.Lerp(buried, final, t),
                    Quaternion.Slerp(tilt, Quaternion.identity, t));
            if (fence) fence.localPosition = Vector3.Lerp(fenceStart, fenceEnd, t);
            yield return null;
        }
        if (building) building.SetLocalPositionAndRotation(final, Quaternion.identity);
        if (fence) fence.localPosition = fenceEnd;
        if (build && office && office.gameObject.activeInHierarchy && db && db.GetPlayer() == owner)
            office.OnLevel1ConstructionDone();
    }

    public static void ShowRank(MenuLevelUpRank screen) => screen.StartCoroutine(RankSequence(screen));

    private static IEnumerator RankSequence(MenuLevelUpRank screen)
    {
        var window = (RectTransform)screen.transform.Find("Window");
        var content = window.Find("BGOverlay");
        var oldRank = content.Find("RankOld");
        var newRank = content.Find("RankNew");
        var rewards = content.Find("Rewards");
        var heading = content.Find("Title");
        var confirm = content.Find("ButtonOK");
        var signature = content.Find("Signature");
        if (signature) signature.gameObject.SetActive(false);
        heading.gameObject.SetActive(true);
        oldRank.gameObject.SetActive(true);
        newRank.gameObject.SetActive(false);
        rewards.gameObject.SetActive(false);
        confirm.gameObject.SetActive(false);
        window.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, 450);
        window.localScale = Vector3.one;
        oldRank.localPosition = Vector3.zero;
        yield return new WaitForSecondsRealtime(1.3f);
        oldRank.gameObject.SetActive(false);
        heading.gameObject.SetActive(false);
        newRank.gameObject.SetActive(true);
        float start = Time.unscaledTime;
        while (Time.unscaledTime - start < .52f)
        {
            float t = Mathf.SmoothStep(0, 1, (Time.unscaledTime - start) / .52f);
            newRank.localPosition = Vector3.up * (120 * t);
            yield return null;
        }
        newRank.localPosition = Vector3.up * 120;
        rewards.localPosition = Vector3.down * 16;
        rewards.gameObject.SetActive(true);
        confirm.gameObject.SetActive(true);
    }

    public static void ConfirmRank(MenuLevelUpRank screen)
    {
        // The controller normally calls this after its signature animation.
        screen.CloseWindow();
    }
    public static void Lighting()
    {
        if (loading)
        {
            Application.backgroundLoadingPriority = savedPriority;
            loading = false;
        }
        SceneManager.sceneLoaded -= CameraSceneLoaded;
        Debug.Log("converted player: terrain ready " + Time.realtimeSinceStartup);
        var diffuse = Shader.Find("Legacy Shaders/Diffuse");
        if (!diffuse || !diffuse.isSupported) return;
        QualitySettings.shadows = ShadowQuality.HardOnly;
        QualitySettings.shadowDistance = 205f;
        QualitySettings.shadowResolution = ShadowResolution.High;
        QualitySettings.shadowCascades = 2;
        QualitySettings.shadowCascade2Split = .38f;
        foreach (var light in Object.FindObjectsOfType<Light>())
        {
            if (light.name != "Sun" || light.type != LightType.Directional) continue;
            var bake = light.bakingOutput;
            bake.isBaked = false;
            bake.lightmapBakeType = LightmapBakeType.Realtime;
            light.bakingOutput = bake;
            light.shadows = LightShadows.Hard;
            light.shadowStrength = .94f;
            light.shadowBias = .04f;
            light.shadowNormalBias = .22f;
            light.shadowNearPlane = .1f;
            light.renderMode = LightRenderMode.ForcePixel;
            RenderSettings.sun = light;
        }

        var textures = Resources.FindObjectsOfTypeAll<Texture2D>();
        QualitySettings.lodBias = 1.15f;
        QualitySettings.anisotropicFiltering = AnisotropicFiltering.ForceEnable;
        QualitySettings.antiAliasing = 2;
        if (Camera.main) Camera.main.allowMSAA = true;
        var foliage = Shader.Find("UI/Default");
        var standard = Shader.Find("Standard");
        var buildings = new List<Bounds>();
        var trees = new List<Bounds>();
        var plants = GameObject.Find("Field and forest");
        if (plants)
        {
            foreach (var r in plants.GetComponentsInChildren<MeshRenderer>())
            {
                var mat = r.sharedMaterial;
                if (!mat || !mat.mainTexture || !mat.mainTexture.name.EndsWith("_Atlas_Billboards")) continue;
                FilterSurface(mat.mainTexture);
                mat.color = new Color(.72f, .76f, .64f);
                mat.renderQueue = 2980;
            }
        }
        foreach (var renderer in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            var material = renderer.sharedMaterial;
            if (material && material.name.StartsWith("Buildings_Atlas", StringComparison.Ordinal))
            {
                var bounds = renderer.bounds;
                if (Mathf.Abs(bounds.min.y - 17.5f) < .75f && bounds.size.y > 2.5f &&
                    bounds.size.x < 80 && bounds.size.z < 80)
                    buildings.Add(bounds);
            }
            if (material && material.name.StartsWith("Branches_") && renderer.name.Contains("UltraLow"))
            {
                var canopy = renderer.bounds;
                if (Mathf.Abs(canopy.min.y - 17.5f) < .8f && canopy.size.x < 14) trees.Add(canopy);
            }
            if (renderer.name == "Runway" && renderer.transform.parent &&
                renderer.transform.parent.name == "Runway_gGoup")
            {
                var runway = renderer.transform.parent.gameObject;
                if (!runway.GetComponent<RunwayLights>()) runway.AddComponent<RunwayLights>().Prepare();
            }
        }
        // Each atlas is shared across many thousands of scene objects.
        foreach (var mat in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (!mat || !mat.shader) continue;
            var name = mat.name;
            bool plant = name.StartsWith("Leaves_") || name.StartsWith("Fronds_") ||
                name.Contains("_Master_Tree_Material_") || name.EndsWith("_Bill_Batch_Mat");
            if (plant || name.StartsWith("Buildings_Atlas") || name.StartsWith("USA_") ||
                name.StartsWith("Road") || name.StartsWith("Highway_") || name.StartsWith("Granite_") ||
                name.StartsWith("Farmland_") ||
                name.StartsWith("TR_") || name == "Ocean")
                FilterSurface(mat.mainTexture);
            if (name == "Interchange_Environment_01" && mat.mainTexture &&
                mat.mainTexture.name == "GroundAtlas")
            {
                // The yard is another alpha decal. Draw it over turf and under shadows.
                FilterSurface(mat.mainTexture);
                mat.renderQueue = 2483;
            }
            if (name == "MapLineRenderer")
            {
                mat.shader = EffectShader("Deck13HH/VFX/Unlit-LineRenderer");
                mat.color = Color.white;
                continue;
            }
            if (name.StartsWith("RoadsDecal_InterchangeStripes_"))
            {
                // World setup changes the legacy road program to an opaque
                // shader. Restore its alpha and the saved albedo binding here.
                var previous = mat.mainTexture;
                mat.shader = EffectShader("Deck13HH/Geometry/PBR-RoadsDecal-Standard");
                mat.color = Color.white;
                var stripe = mat.HasProperty("_AlbedoTex") ? mat.GetTexture("_AlbedoTex") : previous;
                if (stripe)
                {
                    mat.mainTexture = stripe;
                    if (mat.HasProperty("_AlbedoTex"))
                    {
                        mat.mainTextureOffset = mat.GetTextureOffset("_AlbedoTex");
                        mat.mainTextureScale = mat.GetTextureScale("_AlbedoTex");
                    }
                    FilterSurface(stripe);
                }
                continue;
            }
            if (name == "Large_Granite_Rocks_001_mt" && standard && standard.isSupported)
            {
                // Keep the rock's normal and occlusion maps on the lit mesh.
                mat.shader = standard;
                mat.SetFloat("_Metallic", 0);
                mat.SetFloat("_Glossiness", .16f);
                if (mat.GetTexture("_BumpMap")) mat.EnableKeyword("_NORMALMAP");
                FilterSurface(mat.mainTexture);
                continue;
            }
            if (name == "VS_Truck_Chrome" && standard && standard.isSupported)
            {
                // Both desktop editions bind Standard with smoothness in the
                // metallic texture's alpha. Keep rubber and hubs separate.
                mat.shader = standard;
                mat.EnableKeyword("_NORMALMAP");
                mat.EnableKeyword("_METALLICGLOSSMAP");
                mat.SetFloat("_GlossMapScale", 1f);
                FilterSurface(mat.mainTexture);
                continue;
            }
            if (mat.shader.name != "Legacy Shaders/VertexLit") continue;
            if (plant && foliage && mat.mainTexture)
            {
                // The old cutout shader reports support but lacks its player pass.
                // Keep the atlas alpha and both sides of each leaf card.
                mat.shader = foliage;
                mat.color = new Color(.62f, .7f, .54f, 1);
                mat.renderQueue = 2980;
                continue;
            }
            if (mat.name == "Ocean")
            {
                mat.color = new Color(.62f, .563f, .54f);
                mat.mainTextureScale = new Vector2(7, 12);
                continue;
            }
            if (mat.name.StartsWith("Buildings_Atlas")) mat.color = new Color(.89f, .85f, .825f);
            if (mat.name.StartsWith("Buildings_Atlas") || mat.name.StartsWith("USA_") ||
                mat.name.StartsWith("Road") || mat.name.StartsWith("Granite_") || mat.name == "Plane")
                mat.shader = diffuse;
            if (mat.name.StartsWith("USA_") && mat.mainTexture && mat.mainTexture.width >= 1024)
            {
                mat.color = new Color(1f, 1.01f, 1.14f);
            }
        }
        var land = GameObject.Find("MeshTerrain");
        if (land && !land.GetComponent<Shore>())
        {
            var shore = land.AddComponent<Shore>();
            shore.view = Camera.main;
            shore.terrain = land.transform.Find("LOD0");
            shore.Grass = FindTexture(textures, "Grass3");
            shore.Desert = FindTexture(textures, "DesertRock3");
            shore.Load(FindTexture(textures, "Sandybeach3"), FindTexture(textures, "Rock_Mountain_Grey_01_Albedo"),
                FindTexture(textures, "Rock_Mountain_Grey_01_Normal"), diffuse);
            var cast = new GameObject("City ground shadows");
            cast.transform.SetParent(land.transform, true);
            cast.AddComponent<CityShadows>().Prepare(shore.view, buildings, trees);
        }
    }

    // The converted particle shader leaves the runway lights invisible.
    // Batch both rows at the emitter positions, with one travelling pulse.
    private sealed class RunwayLights : MonoBehaviour
    {
        private Mesh mesh;
        private Material glow;
        private Texture2D halo;
        private Renderer lamps;
        private Color32[] colors;
        private float[] phases;
        private float nextUpdate;

        public void Prepare()
        {
            var points = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            var offsets = new List<float>();
            foreach (Transform row in transform)
            {
                if (!row.name.StartsWith("Runwaylights_")) continue;
                foreach (Transform source in row)
                {
                    var emitter = source.GetComponent<ParticleSystemRenderer>();
                    if (!emitter) continue;
                    emitter.enabled = false;
                    var p = transform.InverseTransformPoint(source.position) + Vector3.up * .32f;
                    offsets.Add(-source.localPosition.x);
                    int start = points.Count;
                    for (int i = 0; i < 4; ++i)
                    {
                        var tex = new Vector2(i & 1, i >> 1);
                        uv.Add(tex);
                        points.Add(p + new Vector3((tex.x - .5f) * 4.6f, 0, (tex.y - .5f) * 6.4f));
                    }
                    foreach (int i in new[] { 0, 2, 1, 2, 3, 1 }) triangles.Add(start + i);
                }
            }
            if (points.Count == 0) { enabled = false; return; }
            phases = offsets.ToArray();
            colors = new Color32[points.Count];
            mesh = new Mesh();
            mesh.MarkDynamic();
            mesh.SetVertices(points);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.colors32 = colors;
            var pixels = new Color32[64 * 64];
            for (int i = 0; i < pixels.Length; ++i)
            {
                float x = ((i & 63) - 31.5f) / 32f;
                float y = ((i >> 6) - 31.5f) / 32f;
                float d = x*x + y*y;
                float strength = Mathf.Exp(-d * 30f) + .55f * Mathf.Exp(-d * 4.6f);
                pixels[i] = new Color32(255, 249, 235, (byte)(255 * Mathf.Clamp01(strength)));
            }
            halo = new Texture2D(64, 64, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            halo.SetPixels32(pixels);
            halo.Apply(true, true);
            glow = new Material(EffectShader("Particles/Additive (Soft)")) { mainTexture = halo, renderQueue = 3005 };
            var strip = new GameObject("Runway lighting");
            strip.transform.SetParent(transform, false);
            strip.AddComponent<MeshFilter>().sharedMesh = mesh;
            lamps = strip.AddComponent<MeshRenderer>();
            lamps.sharedMaterial = glow;
            lamps.shadowCastingMode = ShadowCastingMode.Off;
        }

        private void LateUpdate()
        {
            float now = Time.unscaledTime;
            if (!lamps.isVisible || now < nextUpdate) return;
            nextUpdate = now + .025f;
            float sweep = Mathf.Repeat(now * 66, 185f);
            for (int i = 0; i < phases.Length; ++i)
            {
                float distance = sweep - phases[i];
                float pulse = Mathf.Clamp01(1 - Mathf.Abs(distance) / (distance < 0 ? 6f : 17f));
                var color = new Color32(255, 255, 255, (byte)(19 + 236 * pulse));
                for (int j = 0; j < 4; ++j) colors[i * 4 + j] = color;
            }
            mesh.colors32 = colors;
        }

        private void OnDestroy()
        {
            Destroy(halo);
            Destroy(glow);
            Destroy(mesh);
        }
    }

    // The converted city materials can light faces but their legacy shadow
    // passes are absent. Sweep the building footprints once into a common
    // mask. A single union keeps adjacent buildings and LODs from stacking.
    private sealed class CityShadows : MonoBehaviour
    {
        private const int Size = 768;
        private const float Scale = 2f, Half = Size * .5f / Scale;
        private const float Ground = 17.5f; // level23's city platforms
        private readonly Color32[] pixels = new Color32[Size * Size];
        private List<Bounds> blocks, trees;
        private Camera view;
        private Mesh mesh;
        private Material paint;
        private MeshRenderer surface;
        private Texture2D mask;
        private Vector3 direction, focus;
        private bool occupied;

        public void Prepare(Camera camera, List<Bounds> bounds, List<Bounds> canopies)
        {
            view = camera;
            blocks = bounds;
            trees = canopies;
            var shader = Shader.Find("UI/Default");
            if (!view || !shader || blocks.Count == 0) { enabled = false; return; }
            mask = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            paint = new Material(shader) { mainTexture = mask, renderQueue = 2490 };
            mesh = new Mesh {
                vertices = new[] { new Vector3(-Half,0,-Half), new Vector3(-Half,0,Half),
                    new Vector3(Half,0,Half), new Vector3(Half,0,-Half) },
                uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right },
                triangles = new[] { 0,1,2, 0,2,3 }
            };
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            surface = gameObject.AddComponent<MeshRenderer>();
            surface.enabled = false;
            surface.shadowCastingMode = ShadowCastingMode.Off;
            surface.receiveShadows = false;
            surface.sharedMaterial = paint;
        }

        private void Rebuild(Vector3 center, Vector3 ray)
        {
            focus = center;
            direction = ray;
            transform.position = new Vector3(center.x, Ground + .32f, center.z);
            Array.Clear(pixels, 0, pixels.Length);
            occupied = false;
            var shadow = new Color32(9, 19, 28, 255);
            foreach (var b in blocks)
            {
                if (Mathf.Abs(b.center.x-center.x) > Half+80 || Mathf.Abs(b.center.z-center.z) > Half+80) continue;
                float length = Mathf.Min(b.size.y * .84f / Mathf.Max(-ray.y, .35f), 60f);
                float dx = ray.x * length, dz = ray.z * length;
                float left = b.min.x - center.x + Half, right = b.max.x - center.x + Half;
                float low = b.min.z - center.z + Half, high = b.max.z - center.z + Half;
                int first = Mathf.Max(1, Mathf.FloorToInt((low + Mathf.Min(dz, 0f))*Scale));
                int last = Mathf.Min(Size-1, Mathf.CeilToInt((high + Mathf.Max(dz, 0f))*Scale));
                for (int z = first; z < last; ++z)
                {
                    float t0 = 0, t1 = 1;
                    if (Mathf.Abs(dz) > .001f)
                    {
                        float row = (z + .5f) / Scale;
                        float a = (row-low)/dz, c = (row-high)/dz;
                        t0 = Mathf.Clamp01(Mathf.Min(a,c));
                        t1 = Mathf.Clamp01(Mathf.Max(a,c));
                    }
                    int x0 = Mathf.Max(1, Mathf.FloorToInt((left + dx*(dx<0 ? t1 : t0))*Scale));
                    int x1 = Mathf.Min(Size-1, Mathf.CeilToInt((right + dx*(dx<0 ? t0 : t1))*Scale));
                    if (x0 >= x1) continue;
                    occupied = true;
                    for (int x = x0; x < x1; ++x) pixels[z*Size+x] = shadow;
                }
            }
            foreach (var tree in trees)
            {
                var p = tree.center - center + ray * (tree.size.y * .67f / Mathf.Max(-ray.y, .35f));
                if (Mathf.Abs(p.x) > Half || Mathf.Abs(p.z) > Half) continue;
                int cx = Mathf.RoundToInt((p.x + Half) * Scale), cz = Mathf.RoundToInt((p.z + Half) * Scale);
                int r = Mathf.Clamp(Mathf.RoundToInt(tree.extents.x * Scale), 1, 14);
                for (int y = -r; y <= r; ++y)
                for (int x = -r; x <= r; ++x)
                {
                    if (x + cx < 1 || x + cx >= Size-1 || y + cz < 1 || y + cz >= Size-1) continue;
                    if (x*x + y*y < r*r) pixels[(y+cz)*Size + x+cx] = shadow;
                }
                occupied = true;
            }
            if (!occupied) return;
            mask.SetPixels32(pixels);
            mask.Apply(false, false);
        }

        private void LateUpdate()
        {
            var sun = RenderSettings.sun;
            if (!view || !sun || view.transform.position.y >= 185f || view.transform.forward.y > -.25f)
            {
                surface.enabled = false;
                return;
            }
            var eye = view.transform.position;
            var forward = view.transform.forward;
            var center = eye + forward * ((Ground-eye.y)/forward.y);
            var ray = sun.transform.forward;
            if ((center-focus).sqrMagnitude > 48*48 || Vector3.Dot(ray, direction) < .9994f)
                Rebuild(center, ray);
            surface.enabled = occupied && sun.enabled && ray.y < 0;
            if (surface.enabled)
                paint.color = new Color(1, 1, 1, .58f * Mathf.Clamp01(sun.intensity) * Mathf.InverseLerp(185, 115, eye.y));
        }

        private void OnDestroy()
        {
            Destroy(mesh);
            Destroy(paint);
            Destroy(mask);
        }
    }

    private static Shader EffectShader(string name)
    {
        Shader shader = Shader.Find(name);
        return shader && shader.isSupported ? shader : Shader.Find("UI/Default");
    }

    private static void FilterSurface(Texture texture)
    {
        if (!texture || texture.mipmapCount < 2) return;
        texture.filterMode = FilterMode.Trilinear;
        texture.anisoLevel = 8;
        texture.mipMapBias = -.25f;
    }

    private sealed class Shore : MonoBehaviour
    {
        private Material foam;
        public Texture2D Grass, Desert;
        private readonly Material[] ground = new Material[4];

        // The source alpha stores surface data. Only the terrain control
        // maps should contribute opacity to these detail passes.
        private void GroundLayer(int index, Texture2D source)
        {
            var copy = CopyTexture(source, true);
            var pixels = copy.GetPixels32();
            for (int i = 0; i < pixels.Length; ++i)
            {
                var pixel = pixels[i];
                if (index == 0)
                {
                    int d = Mathf.Clamp((pixel.g - 124) * 3, -48, 48);
                    pixel = new Color32((byte)(111 + d), (byte)(119 + d), (byte)(85 + d), 255);
                }
                pixel.a = 255;
                pixels[i] = pixel;
            }
            copy.SetPixels32(pixels);
            copy.Apply(true, true);
            copy.wrapMode = TextureWrapMode.Repeat;
            FilterSurface(copy);
            ground[index] = new Material(Shader.Find("UI/Default")) {
                mainTexture = copy, renderQueue = 2437 - index
            };
        }

        private Texture2D rockFace;
        private Texture2D[] surfFrames;
        private int lastFrame = -1;
        public Camera view;
        public Transform terrain;
        private Transform root;
        private readonly List<Mesh> meshes = new List<Mesh>();
        private Material sand, cliff;

        // The terrain shader is unavailable in the converted player. Bake local
        // contrast from its packed normal map once, leaving the textures intact.
        private void PrepareDetail(Texture2D rock, Texture normals)
        {
            var normalMap = CopyTexture(normals, false);
            var slope = normalMap.GetPixels32();
            Destroy(normalMap);
            var stone = rock.GetPixels32();
            for (int i = 0; i < stone.Length; ++i)
            {
                var shade = (slope[i].g - 128) * 1.15f + (slope[i].a - 125) * .75f;
                var c = (byte)Mathf.Clamp(151 + (stone[i].g - 149) * 1.75f + shade * 1.24f, 20, 240);
                stone[i] = new Color32((byte)(c + 6), c, (byte)(c - 14), 255);
            }
            rockFace = new Texture2D(rock.width, rock.height, TextureFormat.RGBA32, true);
            rockFace.SetPixels32(stone);
            rockFace.Apply(true, true);
            FilterSurface(rockFace);
        }

        public void Load(Texture2D beach, Texture2D rock, Texture normals, Shader diffuse)
        {
            PrepareDetail(rock, normals);
            sand = new Material(diffuse) { mainTexture = beach, color = new Color(.93f, .9f, .79f) };
            cliff = new Material(Shader.Find("UI/Default")) { mainTexture = rockFace, renderQueue = 2430 };
            foam = new Material(EffectShader("Particles/Alpha Blended")) { renderQueue = 2480 };
            GroundLayer(0, Grass);
            GroundLayer(1, beach);
            GroundLayer(2, Desert);
            GroundLayer(3, rock);
            var layers = new[] { sand, cliff, foam, ground[0], ground[1], ground[2], ground[3] };
            var indexedLayout = new[] {
                new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2)
            };
            root = new GameObject("Shoreline").transform;
            root.SetParent(terrain, true);
            var vertices = new[] {
                new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2)
            };
            var path = System.IO.Path.Combine(Application.dataPath, "Coast.bin");
            using (var stream = new System.IO.BinaryReader(System.IO.File.OpenRead(path)))
            {
                int width = stream.ReadInt32(), height = stream.ReadInt32(), frames = stream.ReadInt32();
                if (width != 256 || height != 64 || frames != 72)
                    throw new System.IO.IOException("Invalid surf sequence");
                surfFrames = new Texture2D[frames];
                for (int i = 0; i < frames; ++i)
                {
                    var texture = new Texture2D(width, height, TextureFormat.RGBA32, true);
                    var pixels = stream.ReadBytes(width * height * 4);
                    if (pixels.Length != width * height * 4) throw new System.IO.EndOfStreamException();
                    texture.SetPixelData(pixels, 0);
                    texture.wrapModeV = TextureWrapMode.Clamp;
                    texture.mipMapBias = -.8f;
                    texture.Apply(true, true);
                    surfFrames[i] = texture;
                }
                var layout = new Dictionary<Vector2Int, Transform>();
                int[] indices = new int[0];
                while (stream.BaseStream.Position < stream.BaseStream.Length)
                {
                    var key = new Vector2Int(stream.ReadInt32(), stream.ReadInt32());
                    int layer = stream.ReadInt32();
                    int bytes = stream.ReadInt32();
                    bool indexed = layer >= 3;
                    int stride = indexed ? 24 : 36;
                    int count = bytes / stride;
                    int faceBytes = indexed ? stream.ReadInt32() : 0;
                    if (bytes <= 0 || bytes > 16 * 1024 * 1024 || layer < 0 || layer >= layers.Length ||
                        (indexed ? bytes % 24 != 0 || count > 65535 || faceBytes <= 0 ||
                            faceBytes % 6 != 0 || faceBytes > 1024 * 1024 : bytes % 108 != 0))
                        throw new System.IO.IOException("Invalid terrain block");
                    var data = stream.ReadBytes(bytes);
                    if (data.Length != bytes) throw new System.IO.EndOfStreamException();
                    var mesh = new Mesh { indexFormat = count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                    mesh.SetVertexBufferParams(count, indexed ? indexedLayout : vertices);
                    mesh.SetVertexBufferData(data, 0, 0, bytes);
                    if (indexed)
                    {
                        var faces = stream.ReadBytes(faceBytes);
                        if (faces.Length != faceBytes) throw new System.IO.EndOfStreamException();
                        mesh.SetIndexBufferParams(faceBytes / 2, IndexFormat.UInt16);
                        mesh.SetIndexBufferData(faces, 0, 0, faceBytes);
                        mesh.subMeshCount = 1;
                        mesh.SetSubMesh(0, new SubMeshDescriptor(0, faceBytes / 2));
                    }
                    else
                    {
                        if (indices.Length < count)
                        {
                            indices = new int[count];
                            for (int j = 0; j < count; ++j) indices[j] = j;
                        }
                        mesh.SetIndices(indices, 0, count, MeshTopology.Triangles, 0, true);
                    }
                    // SetVertexBufferData alone leaves these meshes with empty bounds.
                    mesh.RecalculateBounds();
                    mesh.UploadMeshData(true);
                    meshes.Add(mesh);
                    if (!layout.TryGetValue(key, out var area))
                    {
                        area = new GameObject("Coast " + key).transform;
                        area.SetParent(root, false);
                        layout.Add(key, area);
                    }
                    var surface = new GameObject("Shore surface");
                    surface.layer = 0;
                    surface.transform.SetParent(area, false);
                    surface.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = surface.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = layers[layer];
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = layer == 0;
                }
            }
            Debug.Log("converted player: terrain and shoreline sections " + meshes.Count);
        }

        private void LateUpdate()
        {
            if (!root || !view || surfFrames == null) return;
            float height = view.transform.position.y;
            // Do not pay for shadow passes when viewing the national map.
            var source = RenderSettings.sun;
            var shadows = height < 400f ? LightShadows.Hard : LightShadows.None;
            if (source && source.shadows != shadows) source.shadows = shadows;
            bool close = height < 180f && terrain && terrain.gameObject.activeInHierarchy;
            if (root.gameObject.activeSelf != close) root.gameObject.SetActive(close);
            if (!close) return;
            int index = (int)(Time.unscaledTime * 28) % surfFrames.Length;
            if (index == lastFrame) return;
            lastFrame = index;
            foam.mainTexture = surfFrames[index];
        }

        private void OnDestroy()
        {
            foreach (var mesh in meshes) Destroy(mesh);
            Destroy(rockFace);
            foreach (var layer in ground)
            {
                if (!layer) continue;
                Destroy(layer.mainTexture);
                Destroy(layer);
            }
            if (surfFrames != null) foreach (var frame in surfFrames) Destroy(frame);
            Destroy(sand);
            Destroy(cliff);
            Destroy(foam);
        }
    }

    private static Texture2D FindTexture(Texture2D[] all, string name) =>
        Array.Find(all, t => t.name == name);
    // The last waypoint includes the cab's stopping distance. Use the
    // tangent of the approach, even if a long frame moved beyond the bay.
    public static void AlignLoadingBay(Transform cab, List<Vector3> waypoints,
        float height, float clearance, TruckData truck, TerrainManager terrain)
    {
        if (!cab || waypoints == null || waypoints.Count < 2 || !terrain || truck == null ||
            !terrain.CheckIfClient(truck.DestinationLocation)) return;
        var end = waypoints[waypoints.Count - 1];
        for (int i = waypoints.Count - 2; i >= 0; --i)
        {
            var approach = end - waypoints[i];
            if (approach.x * approach.x + approach.z * approach.z < .01f) continue;
            var direction = approach.normalized;
            cab.SetPositionAndRotation(end + Vector3.up * height - direction * clearance,
                Quaternion.LookRotation(direction));
            break;
        }
    }

    // Bind the running model without touching its rig or the menu preview.
    public static void RoadVehicle(Component controller, Color primary, Color secondary)
    {
        if (!controller) return;
        var surface = controller.GetComponent<RoadSurface>();
        if (!surface) surface = controller.gameObject.AddComponent<RoadSurface>();
        surface.Apply(controller is TrailerController, primary, secondary);
    }

    private sealed class RoadSurface : MonoBehaviour
    {
        private Renderer[] parts;
        private bool trailer;
        private static Material shade;
        private static Mesh contact;
        private static int instances;
        private static Camera view;

        // The converted atlas stores the two color slots as shaded swatches
        // (35,42,43) and (93,138,167). Recover the light level of each rather
        // than multiplying the second, blue swatch by the first paint color.
        // Leave neutral metal, windows, lamps and rubber untouched.
        private static readonly Dictionary<(Texture, Color32, Color32), Texture2D> paints =
            new Dictionary<(Texture, Color32, Color32), Texture2D>();

        private static Texture Paint(Texture source, Color32 primary, Color32 secondary)
        {
            var key = (source, primary, secondary);
            if (paints.TryGetValue(key, out var saved) && saved) return saved;
            var result = CopyTexture(source, true);
            var pixels = result.GetPixels32();
            for (int i = 0; i < pixels.Length; ++i)
            {
                var px = pixels[i];
                if (px.b <= px.r || px.g <= px.r) continue;
                bool stripe = px.b * 2 > px.r * 3;
                var tint = stripe ? secondary : primary;
                int level = stripe ? px.b * 255 / 167 : px.g * 255 / 42;
                pixels[i] = new Color32((byte)Math.Min(255, tint.r * level / 255),
                    (byte)Math.Min(255, tint.g * level / 255), (byte)Math.Min(255, tint.b * level / 255), px.a);
            }
            result.SetPixels32(pixels);
            result.Apply(true, true);
            FilterSurface(result);
            paints[key] = result;
            return result;
        }

        private void Awake() { ++instances; }

        public void Apply(bool isTrailer, Color primary, Color secondary)
        {
            trailer = isTrailer;
            if (!trailer) motion = GetComponent<MoveOnPath>();
            var lit = Shader.Find("Legacy Shaders/Specular");
            if (!lit || !lit.isSupported) return;
            parts = GetComponentsInChildren<Renderer>(true);
            var block = new MaterialPropertyBlock();
            foreach (var renderer in parts)
            {
                if (!(renderer is MeshRenderer || renderer is SkinnedMeshRenderer)) continue;
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; ++i)
                {
                    var mat = materials[i];
                    if (!mat || !mat.HasProperty("_MainTex") || !mat.mainTexture) continue;
                    string name = mat.name;
                    if (name.StartsWith("PlayerLogo_ID_", StringComparison.Ordinal))
                    {
                        if (mat.shader.name == "Legacy Shaders/VertexLit" && Shader.Find("UI/Default"))
                        {
                            mat.shader = Shader.Find("UI/Default");
                            mat.color = new Color(.82f,.86f,.89f,1f);
                            mat.renderQueue = 2485;
                        }
                        continue;
                    }
                    bool panels = name.StartsWith("Trailer_", StringComparison.Ordinal);
                    bool cab = name.StartsWith("Truck_Longnose_", StringComparison.Ordinal) ||
                        name.StartsWith("Truck_Flatnose_", StringComparison.Ordinal);
                    bool trim = name.StartsWith("Truck_Parts", StringComparison.Ordinal);
                    if (panels != trailer || !(panels || cab || trim)) continue;
                    if (mat.shader.name == "Legacy Shaders/VertexLit")
                    {
                        mat.shader = lit;
                        mat.SetColor("_SpecColor", trim ? new Color(.32f,.34f,.36f) : new Color(.12f,.14f,.15f));
                        mat.SetFloat("_Shininess", trim ? .55f : .38f);
                        FilterSurface(mat.mainTexture);
                    }
                    if (mat.shader != lit || trim) continue;
                    renderer.GetPropertyBlock(block, i);
                    block.SetTexture("_MainTex", Paint(mat.mainTexture, primary, secondary));
                    renderer.SetPropertyBlock(block, i);
                }
            }
        }

        // Two background cars start at each client. Distant traffic can be
        // suspended at the spawn point, directly inside the loading truck.
        // Suppress only intersecting traffic meshes during the stop. Cargo
        // cars on the carrier have no NpcCar component.
        private MoveOnPath motion;
        private static NpcCar[] traffic;
        private readonly Dictionary<NpcCar, Renderer[]> obscured = new Dictionary<NpcCar, Renderer[]>();
        private readonly List<NpcCar> departed = new List<NpcCar>();
        private float nextCheck;

        private static bool Intersects(Matrix4x4 local, NpcCar car)
        {
            if (!car || !car.gameObject.activeInHierarchy) return false;
            var p = local.MultiplyPoint3x4(car.transform.position);
            return Mathf.Abs(p.x) < 1.18f && Mathf.Abs(p.y) < 1.2f && p.z > -8.1f && p.z < 1.9f;
        }

        private void UpdateBay(bool nearby)
        {
            bool occupied = nearby && motion && motion.IsWaitingForAnimationFinish;
            // Keep existing intersections hidden just until the rear axle
            // clears the spawn point. Do not acquire traffic while driving.
            if (!occupied && obscured.Count == 0) return;
            if (!nearby || !motion || (!occupied && !motion.MoveNow))
            {
                ReleaseBay();
                return;
            }
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + .08f;
            if (traffic == null || traffic.Length == 0 || !traffic[0])
                traffic = Object.FindObjectsByType<NpcCar>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var local = transform.worldToLocalMatrix;
            foreach (var entry in obscured)
            {
                if (Intersects(local, entry.Key)) continue;
                foreach (var part in entry.Value) if (part) part.forceRenderingOff = false;
                departed.Add(entry.Key);
            }
            foreach (var car in departed) obscured.Remove(car);
            departed.Clear();
            if (!occupied) return;
            foreach (var car in traffic)
            {
                if (!Intersects(local, car) || obscured.ContainsKey(car)) continue;
                var renderers = Array.FindAll(car.GetComponentsInChildren<Renderer>(true),
                    part => !part.forceRenderingOff && part is MeshRenderer);
                foreach (var part in renderers) part.forceRenderingOff = true;
                if (renderers.Length != 0) obscured.Add(car, renderers);
            }
        }

        private void ReleaseBay()
        {
            foreach (var set in obscured.Values)
                foreach (var part in set) if (part) part.forceRenderingOff = false;
            obscured.Clear();
        }

        private void OnDisable() { ReleaseBay(); }

        // The converted road shader does not receive shadow maps. Draw at
        // road height, independently for each pivot so the hitch can turn.
        private void LateUpdate()
        {
            if (parts == null) return;
            if (!view) view = Camera.main;
            bool nearby = view && (view.transform.position - transform.position).sqrMagnitude < 150f * 150f;
            if (!trailer) UpdateBay(nearby);
            if (!nearby) return;
            bool visible = false;
            foreach (var r in parts)
                if (r && r.enabled && r.gameObject.activeInHierarchy &&
                    (r is MeshRenderer || r is SkinnedMeshRenderer)) { visible = true; break; }
            if (!visible) return;
            if (!shade)
            {
                var shader = Shader.Find("UI/Default");
                if (!shader || !shader.isSupported) return;
                shade = new Material(shader) { renderQueue = 2491, color = new Color(.025f,.045f,.06f,.54f) };
                contact = new Mesh {
                    vertices = new[] { new Vector3(-.5f,0,-.5f), new Vector3(-.5f,0,.5f),
                        new Vector3(.5f,0,.5f), new Vector3(.5f,0,-.5f) },
                    uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right },
                    triangles = new[] { 0,1,2, 0,2,3 }
                };
            }
            // World lengths, since several trailers use a 0.6 import scale.
            var rotation = transform.rotation;
            var center = transform.position + rotation * new Vector3(0, trailer ? .135f : .16f, trailer ? 2.82f : .32f);
            var sun = RenderSettings.sun;
            Vector3 offset = Vector3.zero;
            if (sun && sun.enabled && sun.transform.forward.y < 0)
            {
                var ray = Quaternion.Inverse(rotation) * sun.transform.forward;
                offset = Vector3.ClampMagnitude(new Vector3(ray.x,0,ray.z) *
                    ((trailer ? 1.65f : 1.3f) / Mathf.Max(.35f,-ray.y)), 2.5f);
            }
            var extent = new Vector3(1.2f + Mathf.Abs(offset.x), 1f, (trailer ? 7.12f : 3.14f) + Mathf.Abs(offset.z));
            var pose = Matrix4x4.TRS(center + rotation * (.5f * offset), rotation, extent);
            Graphics.DrawMesh(contact, pose, shade, gameObject.layer, view, 0, null,
                ShadowCastingMode.Off, false, null, LightProbeUsage.Off);
        }

        private void OnDestroy()
        {
            if (--instances != 0) return;
            foreach (var paint in paints.Values) Destroy(paint);
            paints.Clear();
            Destroy(contact);
            Destroy(shade);
            view = null;
            traffic = null;
        }
    }

    private sealed class PreviewPaint : MonoBehaviour
    {
        public Material body, paintedTrim, trailer, parts, logo, lamps;
        public Mesh lenses;
        public Texture2D steel;
        private Texture2D shade;
        private Material shadow;
        private Mesh footprint;

        private Texture2D chromeMask;
        private Material chrome;
        private Mesh highlights;

        // Sample the fixed preview once. The converted parts atlas encodes
        // the chrome swatch as grey 96..98 and the painted trim as 71.
        // Leave the grille, lamps and rubber visible through the mask.
        public void ReflectTrim(Camera camera)
        {
            if (!camera || !parts || !parts.mainTexture || !RenderSettings.sun) return;
            var eye = camera.transform.position;
            var sun = -RenderSettings.sun.transform.forward;
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            var points = new List<Vector3>();
            var tint = new List<Color>();
            var coords = new List<Vector2>();
            var triangles = new List<int>();
            foreach (var r in GetComponentsInChildren<MeshRenderer>())
            {
                if (!r.enabled || r.name.Contains("LOD") || (r.bounds.center - eye).sqrMagnitude > 400) continue;
                var materials = r.sharedMaterials;
                int section = Array.IndexOf(materials, parts);
                if (section < 0 && paintedTrim) section = Array.IndexOf(materials, paintedTrim);
                var filter = r.GetComponent<MeshFilter>();
                var mesh = filter ? filter.sharedMesh : null;
                if (section < 0 || !mesh || !mesh.isReadable || section >= mesh.subMeshCount) continue;
                var vertices = mesh.vertices;
                var normals = mesh.normals;
                var uv = mesh.uv;
                if (normals.Length != vertices.Length || uv.Length != vertices.Length) continue;
                int first = points.Count;
                var model = r.localToWorldMatrix;
                bool recessed = r.name.StartsWith("Radiator_Grill", StringComparison.Ordinal);
                var normalMatrix = model.inverse.transpose;
                for (int i = 0; i < vertices.Length; ++i)
                {
                    var p = model.MultiplyPoint3x4(vertices[i]);
                    var n = normalMatrix.MultiplyVector(normals[i]).normalized;
                    var view = (eye - p).normalized;
                    var ray = Vector3.Reflect(-view, n);
                    // The environment alternates between asphalt, the fields,
                    // the shaded treeline and the bright sky above the city.
                    float y = ray.y;
                    Color c = Color.Lerp(new Color(.10f,.12f,.14f), new Color(.86f,.78f,.51f),
                        Mathf.Clamp01(1 - Mathf.Abs(y + .15f) * 7) * Mathf.Abs(ray.z));
                    if (y > 0) c = Color.Lerp(new Color(.84f,.92f,.98f), new Color(.21f,.38f,.51f), y);
                    if (Mathf.Abs(y) < .07f) c *= .38f;
                    // The environment palette is in display space. Keep the
                    // recessed grille in shade, retaining its mesh pattern.
                    if (linear) c = c.linear;
                    float spec = Mathf.Pow(Mathf.Clamp01(Vector3.Dot(n, (view + sun).normalized)), 60);
                    c *= recessed ? .21f : .52f;
                    c += new Color(1f, .94f, .79f) * (spec * (recessed ? .6f : 5f));
                    c.a = Vector3.Dot(view, n) > 0 ? (recessed ? .10f : .87f) : 0;
                    points.Add(transform.InverseTransformPoint(p + view * .0014f));
                    tint.Add(c);
                    coords.Add(uv[i]);
                }
                // Legacy meshes have no LOD table. Read the original index
                // range directly instead of requesting the missing LOD 0.
                using (var buffers = Mesh.AcquireReadOnlyMeshData(mesh))
                {
                    var data = buffers[0];
                    var sub = data.GetSubMesh(section);
                    if (sub.topology != MeshTopology.Triangles) continue;
                    first += sub.baseVertex;
                    int end = sub.indexStart + sub.indexCount;
                    if (data.indexFormat == IndexFormat.UInt16)
                    {
                        var indices = data.GetIndexData<ushort>();
                        for (int j = sub.indexStart; j < end; j++) triangles.Add(first + indices[j]);
                    }
                    else
                    {
                        var indices = data.GetIndexData<int>();
                        for (int j = sub.indexStart; j < end; j++) triangles.Add(first + indices[j]);
                    }
                }
            }
            if (triangles.Count == 0) return;
            chromeMask = CopyTexture(parts.mainTexture, true);
            var pixels = chromeMask.GetPixels32();
            for (int i = 0; i < pixels.Length; ++i)
            {
                int swatch = pixels[i].g;
                byte coverage = (byte)Mathf.Clamp(Mathf.Min(swatch - 79, 119 - swatch) * 16, 0, 255);
                pixels[i] = new Color32(255,255,255,coverage);
            }
            chromeMask.SetPixels32(pixels);
            chromeMask.Apply(true, true);
            FilterSurface(chromeMask);
            highlights = new Mesh { name = "Preview reflections", indexFormat = IndexFormat.UInt32 };
            highlights.SetVertices(points);
            highlights.SetColors(tint);
            highlights.SetUVs(0, coords);
            highlights.SetTriangles(triangles, 0);
            highlights.UploadMeshData(true);
            var item = new GameObject("Chrome trim") { layer = gameObject.layer };
            item.transform.SetParent(transform, false);
            item.AddComponent<MeshFilter>().sharedMesh = highlights;
            chrome = new Material(Shader.Find("UI/Default")) { mainTexture = chromeMask, renderQueue = 2484 };
            var renderer = item.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = chrome;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        // Project each part's oriented bounds into one road-space alpha mask.
        // Overlapping wheels, fairings and the trailer share the same shadow.
        public void ProjectShadow(Transform chassis)
        {
            const int size = 384;
            const float span = 18f;
            // The trailer pivot is at its rear axle. The road surface rises
            // slightly along the parked rig toward the tractor.
            var center = chassis.position + chassis.forward * 3.5f + Vector3.up * .162f;
            var pixels = new Color32[size * size];
            var corners = new Vector2[8];
            foreach (var part in GetComponentsInChildren<Renderer>())
            {
                if (!(part is MeshRenderer || part is SkinnedMeshRenderer)) continue;
                if (!part.enabled || part.name.Contains("PlayerLogo")) continue;
                // The parked trailer uses its closed bind pose. Its renderer
                // bounds, unlike its mesh bounds, are relative to the root bone.
                var skin = part as SkinnedMeshRenderer;
                var bounds = skin && skin.sharedMesh ? skin.sharedMesh.bounds : part.localBounds;
                var matrix = skin ? skin.transform.localToWorldMatrix : part.localToWorldMatrix;
                float ymin = size, ymax = 0;
                for (int i = 0; i < 8; ++i)
                {
                    var p = matrix.MultiplyPoint3x4(new Vector3(
                        (i & 1) == 0 ? bounds.min.x : bounds.max.x,
                        (i & 2) == 0 ? bounds.min.y : bounds.max.y,
                        (i & 4) == 0 ? bounds.min.z : bounds.max.z)) - center;
                    // The preview has fixed midday lighting from the field side.
                    var uv = new Vector2(p.x - .28f * p.y, p.z + .69f * p.y) * (size / span)
                           + Vector2.one * (size / 2);
                    corners[i] = uv;
                    ymin = Mathf.Min(ymin, uv.y);
                    ymax = Mathf.Max(ymax, uv.y);
                }
                int end = Mathf.Min(size, Mathf.CeilToInt(ymax));
                for (int z = Mathf.Max(0, Mathf.FloorToInt(ymin)); z < end; ++z)
                {
                    float left = size, right = 0;
                    for (int i = 0; i < 8; ++i)
                    for (int bit = 1; bit <= 4; bit <<= 1)
                    {
                        if ((i & bit) != 0) continue;
                        var a = corners[i];
                        var b = corners[i | bit];
                        if ((a.y > z + .5f) == (b.y > z + .5f)) continue;
                        float x = a.x + (b.x - a.x) * (z + .5f - a.y) / (b.y - a.y);
                        left = Mathf.Min(left, x);
                        right = Mathf.Max(right, x);
                    }
                    int to = Mathf.Min(size, Mathf.CeilToInt(right));
                    for (int x = Mathf.Max(0, Mathf.FloorToInt(left)); x < to; ++x)
                        pixels[z * size + x] = new Color32(9, 14, 23, 211);
                }
            }
            shade = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            shade.SetPixels32(pixels);
            shade.Apply(true, true);
            shadow = new Material(Shader.Find("UI/Default")) { mainTexture = shade, renderQueue = 2489 };
            var obj = new GameObject("Truck shadow") { layer = chassis.gameObject.layer };
            obj.transform.position = center;
            obj.transform.SetParent(transform, true);
            float r = span / 2;
            footprint = new Mesh {
                vertices = new[] { new Vector3(-r,0,-r), new Vector3(-r,0,r), new Vector3(r,0,r), new Vector3(r,0,-r) },
                uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right },
                triangles = new[] { 0,1,2, 0,2,3 }
            };
            obj.AddComponent<MeshFilter>().sharedMesh = footprint;
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = shadow;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        public void SetColors(PlayerData data)
        {
            Color paint = data.PlayerColor;
            paint.a = 1;
            if (body)
            {
                body.color = Color.Lerp(paint, new Color(.14f, .23f, .20f), .28f) * new Color(.70f, .81f, .77f);
                body.SetColor("_SpecColor", new Color(.24f, .26f, .24f));
                body.SetFloat("_Shininess", .49f);
            }
            if (body && paintedTrim)
            {
                paintedTrim.color = body.color * new Color(1.48f, 1.65f, 1.6f);
                paintedTrim.SetColor("_SpecColor", new Color(.13f, .16f, .15f));
                paintedTrim.SetFloat("_Shininess", .50f);
            }
            if (trailer) trailer.color = Color.Lerp(paint, new Color(.35f, .43f, .46f), .6f);
        }

        private void OnDestroy()
        {
            Destroy(chromeMask);
            Destroy(chrome);
            Destroy(highlights);
            Destroy(footprint);
            Destroy(shade);
            Destroy(shadow);
            Destroy(body);
            Destroy(paintedTrim);
            Destroy(trailer);
            Destroy(parts);
            Destroy(steel);
            Destroy(logo);
            Destroy(lenses);
            Destroy(lamps);
        }
    }

    public static void RefreshPaint(MenuCreateCompanyPlayer menu)
    {
        var truck = GameObject.Find("CreateCompanyPlayerTruck");
        if (!truck || menu.NewPlayerData == null) return;
        var paint = truck.GetComponent<PreviewPaint>();
        if (!paint) return;
        paint.SetColors(menu.NewPlayerData);
        foreach (var renderer in truck.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!renderer.name.Contains("PlayerLogo") || !renderer.sharedMaterial) continue;
            if (!paint.logo) paint.logo = new Material(Shader.Find("UI/Default"))
            {
                renderQueue = 2485, color = new Color(.62f, .74f, .8f)
            };
            if (renderer.sharedMaterial != paint.logo)
            {
                paint.logo.mainTexture = renderer.sharedMaterial.mainTexture;
                renderer.sharedMaterial = paint.logo;
            }
        }
    }

    // The preview bumper combines its lamp faces and metal trim in one
    // material. Keep the two illuminated insets in bumper coordinates.
    private static void Headlights(Transform bumper, PreviewPaint paint)
    {
        if (paint.lenses) return;
        var lights = new GameObject("Headlights");
        lights.layer = bumper.gameObject.layer;
        lights.transform.SetParent(bumper, false);
        var points = new Vector3[8];
        for (int i = 0; i < 8; ++i)
        {
            float x = (i & 1) == 0 ? .352f : .557f;
            float y = (i & 2) == 0 ? .381f : .495f;
            points[i] = new Vector3(i < 4 ? x : -x, y, 1.96f - .105f * x);
        }
        paint.lenses = new Mesh { vertices = points, triangles = new[] { 0,1,2,2,1,3,4,6,5,5,6,7 } };
        lights.AddComponent<MeshFilter>().sharedMesh = paint.lenses;
        var renderer = lights.AddComponent<MeshRenderer>();
        paint.lamps = new Material(Shader.Find("UI/Default")) { color = new Color(.86f, .98f, 1) };
        renderer.sharedMaterial = paint.lamps;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
    }

    private static void PrepareTruck(GameObject truck)
    {
        if (truck.GetComponent<PreviewPaint>()) return;
        var trailer = truck.transform.Find("Truck_4axles_d_e/Trailer_DryVan");
        if (!trailer) return;
        var paint = truck.AddComponent<PreviewPaint>();
        foreach (var group in truck.GetComponentsInChildren<LODGroup>(true)) group.ForceLOD(0);
        var gloss = Shader.Find("Legacy Shaders/Specular");
        if (!gloss || !gloss.isSupported) return;
        foreach (var renderer in truck.GetComponentsInChildren<Renderer>(true))
        {
            if (!(renderer is MeshRenderer || renderer is SkinnedMeshRenderer)) continue;
            if (renderer.name == "Chassis_FrontBumper_5") Headlights(renderer.transform, paint);
            var materials = renderer.sharedMaterials;
            bool updated = false;
            for (int j = 0; j < materials.Length; ++j)
            {
                var mat = materials[j];
                if (!mat) continue;
                if (mat.name == "Truck_Longnose_Medium" || mat.name == "Truck_Longnose_Modern")
                {
                    if (!paint.body) paint.body = new Material(gloss) { color = new Color(.26f, .32f, .31f) };
                    materials[j] = paint.body;
                }
                else if (mat.name == "Trailer_Dryvan_mat")
                {
                    if (!paint.trailer)
                    {
                        paint.steel = TrailerPanels(mat.mainTexture);
                        paint.trailer = new Material(gloss) { mainTexture = paint.steel };
                    }
                    materials[j] = paint.trailer;
                }
                else if (mat.name == "Truck_Parts")
                {
                    if (!paint.parts) paint.parts = new Material(gloss) { mainTexture = mat.mainTexture, color = Color.white * 1.23f };
                    // The cab and fenders share the parts atlas but
                    // carry the paint swatch. Retain the glass submesh.
                    if (renderer.name.StartsWith("Cabin_Daily", StringComparison.Ordinal) ||
                        renderer.name.StartsWith("Chassis_Fender", StringComparison.Ordinal) ||
                        renderer.name.StartsWith("Cabin_Sleeper", StringComparison.Ordinal) ||
                        renderer.name.StartsWith("Sleeper_Roof", StringComparison.Ordinal))
                    {
                        if (!paint.paintedTrim) paint.paintedTrim = new Material(paint.parts);
                        materials[j] = paint.paintedTrim;
                    }
                    else materials[j] = paint.parts;
                }
                else continue;
                updated = true;
            }
            if (updated) renderer.sharedMaterials = materials;
        }
        paint.ProjectShadow(trailer);
        try { paint.ReflectTrim(Camera.main); }
        catch (Exception e) { Debug.LogWarning("converted player preview reflection skipped: " + e.Message); }
        var menu = Object.FindObjectOfType<MenuCreateCompanyPlayer>();
        if (menu) RefreshPaint(menu);
    }

    // Decode the albedo of the unpainted riveted panels without the blue
    // livery stripe. This is a private material for the company preview.
    private static Texture2D TrailerPanels(Texture source)
    {
        var panels = CopyTexture(source, true);
        var pixels = panels.GetPixels32();
        for (int i = 0; i < pixels.Length; ++i)
        {
            int value = pixels[i].g;
            var grey = (byte)(value > 47 ? 182 : Mathf.Clamp(value * 5 + 32, 62, 215));
            pixels[i] = new Color32(grey, grey, grey, 255);
        }
        panels.SetPixels32(pixels);
        panels.Apply(true, true);
        FilterSurface(panels);
        return panels;
    }

    private static Texture2D CopyTexture(Texture source, bool srgb)
    {
        var rt = RenderTexture.GetTemporary(source.width, source.height, 0,
            RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
        var previous = RenderTexture.active;
        try
        {
            Graphics.Blit(source, rt);
            RenderTexture.active = rt;
            var copy = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true, !srgb);
            copy.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0, false);
            return copy;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
        }
    }
}
