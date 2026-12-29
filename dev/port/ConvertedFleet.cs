using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// converted player. The original method allocates two lists for every moving truck on every frame.
// Retain its exact angle calculation and reuse the result until the route or curve window changes.
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0])));
using var module = ModuleDefinition.ReadModule(args[0], new ReaderParameters { AssemblyResolver = resolver });
var motion = module.GetType("Cargo.MoveOnPath");
var curve = motion.Methods.Single(x => x.Name == "GetCurveAngle" && !x.HasParameters);
if (motion.Methods.Any(x => x.Name == "CalculateTruckCurveAngle") ||
    curve.Body.Instructions.Count(x => x.OpCode == OpCodes.Newobj) != 2)
    throw new InvalidDataException("Expected unmodified truck curve calculation");

var inputs = new[] { "path", "actualWaypoint", "curveSpeedWaypointOffset", "curveSpeedWaypointAmount" }
    .Select(name => motion.Fields.Single(f => f.Name == name)).ToArray();
var cached = inputs.Select(f => new FieldDefinition("cached_" + f.Name, FieldAttributes.Private, f.FieldType)).ToArray();
var value = new FieldDefinition("cachedTruckCurveAngle", FieldAttributes.Private, module.TypeSystem.Single);
foreach (var field in cached) motion.Fields.Add(field);
motion.Fields.Add(value);
var calculate = new MethodDefinition("CalculateTruckCurveAngle", MethodAttributes.Private, module.TypeSystem.Single);
motion.Methods.Add(calculate);
calculate.Body = curve.Body;
curve.Body = new MethodBody(curve);
var il = curve.Body.GetILProcessor();
var miss = il.Create(OpCodes.Ldarg_0);
for (int i = 0; i < inputs.Length; ++i)
{
    il.Emit(OpCodes.Ldarg_0);
    il.Emit(OpCodes.Ldfld, inputs[i]);
    il.Emit(OpCodes.Ldarg_0);
    il.Emit(OpCodes.Ldfld, cached[i]);
    il.Emit(OpCodes.Bne_Un, miss);
}
il.Emit(OpCodes.Ldarg_0);
il.Emit(OpCodes.Ldfld, value);
il.Emit(OpCodes.Ret);
il.Append(miss);
il.Emit(OpCodes.Ldarg_0);
il.Emit(OpCodes.Call, calculate);
il.Emit(OpCodes.Stfld, value);
for (int i = 0; i < inputs.Length; ++i)
{
    il.Emit(OpCodes.Ldarg_0);
    il.Emit(OpCodes.Ldarg_0);
    il.Emit(OpCodes.Ldfld, inputs[i]);
    il.Emit(OpCodes.Stfld, cached[i]);
}
il.Emit(OpCodes.Ldarg_0);
il.Emit(OpCodes.Ldfld, value);
il.Emit(OpCodes.Ret);

// Apply only to the per-client map overlays. Their original font creates unsupported
// distance field materials when a delivery or reputation change becomes visible.
var client = module.GetType("Cargo.UiIconClient");
using var helper = ModuleDefinition.ReadModule(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0])), "GameplayFixes.dll"));
var setLabel = module.ImportReference(helper.GetType("GameplayFixes").Methods.Single(m => m.Name == "SetMapLabel"));
int replaced = 0;
foreach (var method in client.Methods.Where(m => m.Name == "MoneyEarned" || m.Name == "ChangeReputation"))
{
    foreach (var ins in method.Body.Instructions.Where(x => x.Operand is MethodReference mr && mr.Name == "set_text"))
    {
        ins.OpCode = OpCodes.Call;
        ins.Operand = setLabel;
        replaced++;
    }
}
if (replaced != 3) throw new InvalidDataException("Unexpected delivery overlay setters");

// Keep the original Easy Save layout and encryption. Only the sprite's nested type
// dispatch needs an explicit type, as the runtime can reuse a stale generic type.
var es2Path = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0])), "ES2.dll");
using var es2 = ModuleDefinition.ReadModule(es2Path, new ReaderParameters { AssemblyResolver = resolver });
var sprite = es2.GetType("ES2_Sprite").Methods.Single(m => m.Name == "Write");
var write = es2.GetType("ES2Writer").Methods.Single(m => m.Name == "Write" && m.Parameters.Count == 2 &&
    m.Parameters[0].ParameterType.IsGenericParameter && m.Parameters[1].ParameterType.Name == "ES2Type");
var types = new[] { "ES2_Texture2D", "ES2_Rect", "ES2_Vector2", "ES2_float", "ES2_string" };
var calls = sprite.Body.Instructions.Where(i => i.Operand is GenericInstanceMethod g && g.Name == "Write").ToArray();
if (calls.Length != types.Length) throw new InvalidDataException("Unexpected sprite format");
var writer = sprite.Body.GetILProcessor();
for (var index = 0; index < calls.Length; ++index)
{
    var method = (GenericInstanceMethod)calls[index].Operand;
    var type = es2.GetType(types[index]);
    var ctor = type.Methods.Single(m => m.IsConstructor && !m.HasParameters && !m.IsStatic);
    if (!type.Methods.Single(m => m.Name == "Write").Body.Instructions.Any(i => i.Operand is TypeReference tr &&
        tr.FullName == method.GenericArguments[0].FullName) && method.GenericArguments[0].Name != "String")
        throw new InvalidDataException("Unexpected sprite field");
    writer.InsertBefore(calls[index], writer.Create(OpCodes.Newobj, ctor));
    var call = new GenericInstanceMethod(write);
    call.GenericArguments.Add(method.GenericArguments[0]);
    calls[index].Operand = call;
}
es2.Write(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[1])), "ES2.dll"));

// Attach once, when the first menu is shown, so the registered writer is the one
// used by the game. Keep both the menu and the window close button on Unity's quit path.
var menu = module.GetType("Cargo.WindowHandler").Methods.Single(m => m.Name == "OnLoadTerrainDone");
var showMenu = menu.Body.Instructions.Single(i => i.Operand is MethodReference mr && mr.Name == "ShowMainMenu");
var finish = module.GetType("Cargo.SaveGameManager").Methods.Single(m => m.Name == "InvokeAutosave")
    .Body.Instructions.Single(i => i.Operand is MethodReference mr && mr.Name == "FinishSave");
var register = module.ImportReference(helper.GetType("GameplayFixes").Methods.Single(m => m.Name == "ConfigurePlayer"));
var actionCtor = new MethodReference(".ctor", module.TypeSystem.Void, register.Parameters[0].ParameterType) { HasThis = true };
actionCtor.Parameters.Add(new ParameterDefinition(module.TypeSystem.Object));
actionCtor.Parameters.Add(new ParameterDefinition(module.TypeSystem.IntPtr));
var menuIL = menu.Body.GetILProcessor();
menuIL.InsertBefore(showMenu, menuIL.Create(OpCodes.Ldnull));
menuIL.InsertBefore(showMenu, menuIL.Create(OpCodes.Ldftn, (MethodReference)finish.Operand));
menuIL.InsertBefore(showMenu, menuIL.Create(OpCodes.Newobj, actionCtor));
menuIL.InsertBefore(showMenu, menuIL.Create(OpCodes.Call, register));

// Preserve the curve window and compute its maximum angle without allocating per waypoint.
var pathField = (FieldReference)calculate.Body.Instructions[1].Operand;
var vectorPath = (FieldReference)calculate.Body.Instructions[2].Operand;
var settings = inputs.Skip(1).ToArray();
var angle = module.ImportReference(helper.GetType("GameplayFixes").Methods.Single(m => m.Name == "TruckCurve"));
calculate.Body = new Mono.Cecil.Cil.MethodBody(calculate);
var angleIL = calculate.Body.GetILProcessor();
angleIL.Emit(OpCodes.Ldarg_0);
angleIL.Emit(OpCodes.Ldfld, pathField);
angleIL.Emit(OpCodes.Ldfld, vectorPath);
foreach (var field in settings)
{
    angleIL.Emit(OpCodes.Ldarg_0);
    angleIL.Emit(OpCodes.Ldfld, field);
}
angleIL.Emit(OpCodes.Call, angle);
angleIL.Emit(OpCodes.Ret);


// Keep the full collision and lane-handling path for actual hits.
var ray = motion.Methods.Single(m => m.Name == "RaycastForward");
var rayIL = ray.Body.GetILProcessor();
var rayStart = ray.Body.Instructions.First();
var traffic = module.ImportReference(helper.GetType("GameplayFixes").Methods.Single(m => m.Name == "PossibleTraffic"));
var getTransform = ray.Body.Instructions.First(i => i.Operand is MethodReference mr && mr.Name == "get_transform");
var lane = motion.Fields.Single(f => f.Name == "isLeftLaneFree");
var mask = motion.Fields.Single(f => f.Name == "raycastLayer");
var range = motion.Fields.Single(f => f.Name == "raycastForwardWaypointOffset");
var rayGuard = new[] {
    rayIL.Create(OpCodes.Ldarg_0), rayIL.Create(OpCodes.Ldfld, pathField),
    rayIL.Create(OpCodes.Ldfld, vectorPath), rayIL.Create(OpCodes.Ldarg_0),
    rayIL.Create(OpCodes.Ldfld, settings[0]), rayIL.Create(OpCodes.Ldarg_0),
    rayIL.Create(OpCodes.Ldfld, range), rayIL.Create(OpCodes.Ldarg_0),
    rayIL.Create(OpCodes.Callvirt, (MethodReference)getTransform.Operand),
    rayIL.Create(OpCodes.Ldarg_0), rayIL.Create(OpCodes.Ldfld, mask),
    rayIL.Create(OpCodes.Call, traffic), rayIL.Create(OpCodes.Brtrue, rayStart),
    rayIL.Create(OpCodes.Ldarg_0), rayIL.Create(OpCodes.Ldc_I4_1), rayIL.Create(OpCodes.Stfld, lane),
    rayIL.Create(OpCodes.Ret)
};
foreach (var op in rayGuard) rayIL.InsertBefore(rayStart, op);

// Every waypoint tests a different section ahead. The same side ray is
// independent of that loop's index, so issue it only on the last iteration.
var side = ray.Body.Instructions.Single(i => i.Operand is MethodReference mr && mr.Name == "Raycast");
var beginSide = ray.Body.Instructions.Last(i => i.Operand == lane && i.Previous.OpCode == OpCodes.Ldc_I4_1).Previous.Previous;
var step = ray.Body.Instructions.Single(i => i.OpCode == OpCodes.Stloc_1 && i.Previous.OpCode == OpCodes.Add)
    .Previous.Previous.Previous;
if (step.OpCode != OpCodes.Ldloc_1 || step.Next.OpCode != OpCodes.Ldc_I4_1 ||
    side.Offset <= beginSide.Offset || side.Offset >= step.Offset)
    throw new InvalidDataException("Unexpected raycast loop");
var checkSide = new[] {
    rayIL.Create(OpCodes.Ldloc_1), rayIL.Create(OpCodes.Ldc_I4_1), rayIL.Create(OpCodes.Add),
    rayIL.Create(OpCodes.Ldarg_0), rayIL.Create(OpCodes.Ldfld, range), rayIL.Create(OpCodes.Blt, step)
};
foreach (var i in ray.Body.Instructions.Where(i => i.Operand == beginSide)) i.Operand = checkSide[0];
foreach (var i in checkSide) rayIL.InsertBefore(beginSide, i);

// The truck keeps the same Transform throughout a movement pass, including turns.
var movement = motion.Methods.Single(m => m.Name == "Move" && m.Parameters.Count == 1);
var moveIL = movement.Body.GetILProcessor();
var moveTransform = movement.Body.Instructions.Where(i => i.Operand is MethodReference mr && mr.Name == "get_transform" && i.Previous.OpCode == OpCodes.Ldarg_0).ToArray();
if (moveTransform.Length < 6) throw new InvalidDataException("Unexpected movement transform access");
var bodyTransform = new VariableDefinition(((MethodReference)moveTransform[0].Operand).ReturnType);
movement.Body.Variables.Add(bodyTransform);
var startMove = movement.Body.Instructions.First();
moveIL.InsertBefore(startMove, moveIL.Create(OpCodes.Ldarg_0));
moveIL.InsertBefore(startMove, moveIL.Create(OpCodes.Call, (MethodReference)moveTransform[0].Operand));
moveIL.InsertBefore(startMove, moveIL.Create(OpCodes.Stloc, bodyTransform));
foreach (var op in moveTransform)
{
    op.Previous.OpCode = OpCodes.Ldloc;
    op.Previous.Operand = bodyTransform;
    op.OpCode = OpCodes.Nop;
    op.Operand = null;
}
// A repeated CanvasGroup write dirties the UI even if its value is unchanged.
var fader = module.GetType("Deck13HH.UI.MapUiIconFader").Methods.Single(m => m.Name == "Update");
var group = fader.Body.Instructions.Single(i => i.Operand is MethodReference mr && mr.Name == "set_blocksRaycasts");
group.OpCode = OpCodes.Call;
group.Operand = module.ImportReference(helper.GetType("GameplayFixes").Methods.Single(m => m.Name == "SetRaycasts"));

var hud = module.GetType("Cargo.MenuHUDTopCenter").Methods.Single(m => m.Name == "UpdateTime");
var clockIL = hud.Body.GetILProcessor();
var clockStart = hud.Body.Instructions.First();
var refreshClock = module.ImportReference(helper.GetType("GameplayFixes").Methods.Single(m => m.Name == "ClockChanged"));
clockIL.InsertBefore(clockStart, clockIL.Create(OpCodes.Call, refreshClock));
clockIL.InsertBefore(clockStart, clockIL.Create(OpCodes.Brtrue, clockStart));
clockIL.InsertBefore(clockStart, clockIL.Create(OpCodes.Ret));

// A truck event can interrupt the staff list's five-row coroutine. The update-only
// path cannot create missing rows, so rebuild if the interrupted pool is incomplete.
var staff = module.GetType("Cargo.MenuDriversStaff");
var staffRefresh = staff.Methods.Single(m => m.Name == "Refresh");
var stop = staffRefresh.Body.Instructions.Single(i => i.Operand is MethodReference mr && mr.Name == "StopAllCoroutines");
var choose = stop.Next.Next;
if (stop.Next.OpCode != OpCodes.Ldarg_1 || choose.OpCode != OpCodes.Brfalse)
    throw new InvalidDataException("Unexpected staff refresh dispatch");
var createRows = choose.Next;
var renewRows = (Instruction)choose.Operand;
var staffIL = staffRefresh.Body.GetILProcessor();
var view = staff.Fields.Single(f => f.Name == "scrollView");
var drivers = staff.Fields.Single(f => f.Name == "drivers");
var renew = staff.NestedTypes.Single(t => t.Name.StartsWith("<RenewDataOfItems>")).Methods.Single(m => m.Name == "MoveNext");
var rows = (FieldReference)renew.Body.Instructions.First(i => i.Operand is FieldReference f && f.Name == "items").Operand;
var counts = renew.Body.Instructions.Where(i => i.Operand is MethodReference mr && mr.Name == "get_Count").ToArray();
if (counts.Length != 2) throw new InvalidDataException("Unexpected staff list counts");
choose.OpCode = OpCodes.Brtrue;
choose.Operand = createRows;
var check = new[] {
    staffIL.Create(OpCodes.Ldarg_0), staffIL.Create(OpCodes.Ldfld, view), staffIL.Create(OpCodes.Ldfld, rows),
    staffIL.Create(OpCodes.Callvirt, (MethodReference)counts[0].Operand),
    staffIL.Create(OpCodes.Ldarg_0), staffIL.Create(OpCodes.Ldfld, drivers),
    staffIL.Create(OpCodes.Callvirt, (MethodReference)counts[1].Operand),
    staffIL.Create(OpCodes.Beq, renewRows)
};
foreach (var op in check) staffIL.InsertBefore(createRows, op);

// Preserve the game's own resolution selector, including its confirmation and settings flow.
var uiFix = helper.GetType("GameplayFixes");
MethodReference UiMethod(string name) => module.ImportReference(uiFix.Methods.Single(m => m.Name == name));
var options = module.GetType("Cargo.OptionsManager");
var readModes = options.Methods.Single(m => m.Name == "ReadUserDisplayResolutions");
var resolutions = options.Fields.Single(f => f.Name == "strResolutionsList");
readModes.Body = new Mono.Cecil.Cil.MethodBody(readModes);
var modesIL = readModes.Body.GetILProcessor();
modesIL.Emit(OpCodes.Ldarg_0);
modesIL.Emit(OpCodes.Call, UiMethod("MacDisplayModes"));
modesIL.Emit(OpCodes.Stfld, resolutions);
modesIL.Emit(OpCodes.Ret);

var startup = options.Methods.Single(m => m.Name == "SetGameStartGraphicSettings");
var resolution = startup.Body.Instructions.Single(i => i.Operand is MethodReference mr && mr.Name == "SetResolution");
var startupIL = startup.Body.GetILProcessor();
var current = startup.Body.Instructions.Last(i => i.Offset < resolution.Offset &&
    i.Operand is FieldReference f && f.Name == "currentScreenWidth").Previous;
foreach (var op in startup.Body.Instructions.SkipWhile(i => i != current).TakeWhile(i => i != resolution))
{
    if (op == current) continue;
    op.OpCode = OpCodes.Nop;
    op.Operand = null;
}
resolution.Operand = UiMethod("SetStartupDisplay");

var optionsMenu = module.GetType("Cargo.MenuOptions");
var optionsOpen = optionsMenu.Methods.Single(m => m.Name == "OnWindowOpen");
var preset = optionsOpen.Body.Instructions.Single(i => i.Operand is MethodReference mr && mr.Name == "PresetAllSettings");
var optionsIL = optionsOpen.Body.GetILProcessor();
optionsIL.InsertAfter(preset, optionsIL.Create(OpCodes.Call, UiMethod("SetMenuBehindOptions")));
optionsIL.InsertAfter(preset, optionsIL.Create(OpCodes.Ldarg_0));
var back = optionsMenu.Methods.Single(m => m.Name == "OnButtonBack");
var backIL = back.Body.GetILProcessor();
backIL.InsertBefore(back.Body.Instructions.First(), backIL.Create(OpCodes.Call, UiMethod("RestoreMenuSigns")));

var licensePanel = module.GetType("Cargo.MenuInfoWindowTruckGeneral");
var refreshLicenses = licensePanel.Methods.Single(m => m.Name == "Refresh");
var locked = refreshLicenses.Body.Instructions.Where(i => i.Operand is FieldReference f &&
    f.Name == "Black_SlightlyTransparent").ToArray();
if (locked.Length != 6) throw new InvalidDataException("Expected six driver license indicators");
foreach (var op in locked)
{
    op.OpCode = OpCodes.Call;
    op.Operand = UiMethod("InactiveLicense");
}

var truckView = module.GetType("Cargo.MenuInfoWindowTruck").Methods.Single(m => m.Name == "OnButtonClose");
var windowName = truckView.Body.Instructions.Single(i => i.Operand is FieldReference fr && fr.Name == "uniqueIdentifier");
var owner = windowName.Previous.Previous;
if (owner.OpCode != OpCodes.Ldarg_0 || windowName.Next.OpCode != OpCodes.Ldc_I4_0)
    throw new InvalidDataException("Unexpected truck close button");
owner.OpCode = OpCodes.Ldstr;
owner.Operand = "MenuInfo";
windowName.Previous.OpCode = OpCodes.Nop;
windowName.Previous.Operand = null;
windowName.OpCode = OpCodes.Nop;
windowName.Operand = null;
var apply = optionsMenu.Methods.Single(m => m.Name == "ApplyMainGraphicSettings");
var applyIL = apply.Body.GetILProcessor();
var endApply = apply.Body.Instructions.Last();
var managerField = optionsMenu.Fields.Single(f => f.Name == "optionsManager");
applyIL.InsertBefore(endApply, applyIL.Create(OpCodes.Ldarg_0));
applyIL.InsertBefore(endApply, applyIL.Create(OpCodes.Ldfld, managerField));
applyIL.InsertBefore(endApply, applyIL.Create(OpCodes.Call, UiMethod("SaveDisplay")));

// The converted scene uses the built-in fog setting without a GlobalFog effect.
// Keep following/unfollowing the truck even when that optional component is absent.
var camera = module.GetType("Deck13HH.RTSCamera").Methods.Single(m => m.Name == "OnCameraSetFollowerMode");
var fog = camera.Body.Instructions.Where(i => i.Operand is MethodReference mr && mr.Name == "set_enabled").ToArray();
if (fog.Length != 2 || fog.Any(op => !(op.Previous.Previous.Operand is FieldReference f && f.Name == "globalFog")))
    throw new InvalidDataException("Unexpected camera fog controls");
foreach (var op in fog)
{
    op.OpCode = OpCodes.Call;
    op.Operand = UiMethod("SetOptionalEffect");
}

// Preserve city discovery, news ticker, tutorial and quest events. During a busy
// fleet run the three automatic windows are expensive and interrupt the simulation.
var arrival = module.GetType("Cargo.TruckManager").Methods.Single(m => m.Name == "VisitLocation");
var requests = arrival.Body.Instructions.Where(i => i.Operand is MethodReference mr &&
    mr.DeclaringType.Name == "WindowManager" && (mr.Name == "OpenWindow" || mr.Name == "CloseWindow")).ToArray();
if (requests.Length != 3) throw new InvalidDataException("Unexpected arrival popup calls");
var firstWindow = arrival.Body.Instructions.First(x => (x.Operand as string) == "MenuInfo");
var afterWindows = requests.Last().Next;
var arrivalIL = arrival.Body.GetILProcessor();
var dbField = arrival.DeclaringType.Fields.Single(f => f.Name == "dDB");
arrivalIL.InsertBefore(firstWindow, arrivalIL.Create(OpCodes.Ldarg_0));
arrivalIL.InsertBefore(firstWindow, arrivalIL.Create(OpCodes.Ldfld, dbField));
arrivalIL.InsertBefore(firstWindow, arrivalIL.Create(OpCodes.Call, UiMethod("UseArrivalTicker")));
arrivalIL.InsertBefore(firstWindow, arrivalIL.Create(OpCodes.Brtrue, afterWindows));

// The aircraft scene is loaded just before the first menu becomes available.
menuIL.InsertBefore(showMenu, menuIL.Create(OpCodes.Call, UiMethod("RestoreSpray")));
menuIL.InsertBefore(showMenu, menuIL.Create(OpCodes.Call, UiMethod("HideStoryBars")));

var visited = arrival.DeclaringType.Methods.Single(m => m.Name == "GetVisitedCitys");
var fields = new[] { "dDB", "terrainManager", "visitedCitysOutputList" }
    .Select(name => visited.DeclaringType.Fields.Single(f => f.Name == name)).ToArray();
visited.Body = new Mono.Cecil.Cil.MethodBody(visited);
var cityIL = visited.Body.GetILProcessor();
foreach (var field in fields)
{
    cityIL.Emit(OpCodes.Ldarg_0);
    cityIL.Emit(OpCodes.Ldfld, field);
}
cityIL.Emit(OpCodes.Call, UiMethod("VisitedCities"));
cityIL.Emit(OpCodes.Ret);

// A blank start filter causes a global contract scan on every first visit.
var jobs = module.GetType("Cargo.JobFactory");
var newLocation = jobs.Methods.Single(m => m.Name == "OnTruckReachedNewLocation");
var jobIL = newLocation.Body.GetILProcessor();
var filter = jobs.Fields.Single(f => f.Name == "startCitiesForJobCreate");
var terrainField = jobs.Fields.Single(f => f.Name == "terrainManager");
var onArrival = newLocation.Body.Instructions.Single(i => i.Operand is MethodReference mr && mr.Name == "Clear").Next;
foreach (var op in new[] {
    jobIL.Create(OpCodes.Ldarg_0), jobIL.Create(OpCodes.Ldfld, terrainField),
    jobIL.Create(OpCodes.Ldloc_0), jobIL.Create(OpCodes.Ldarg_0),
    jobIL.Create(OpCodes.Ldfld, filter), jobIL.Create(OpCodes.Call, UiMethod("CollectArrivalClients"))
}) jobIL.InsertBefore(onArrival, op);

// Keep client and offer data local to the current job generation pass.
var database = module.GetType("Cargo.DynamicDatabase");
var jobList = database.Fields.Single(f => f.Name == "jobs");
ILProcessor Replace(MethodDefinition method)
{
    method.Body = new Mono.Cecil.Cil.MethodBody(method);
    return method.Body.GetILProcessor();
}
var search = jobs.Methods.Single(m => m.Name == "FindConnectionTargetsByType");
var searchIL = Replace(search);
searchIL.Emit(OpCodes.Ldarg_0);
searchIL.Emit(OpCodes.Ldfld, jobs.Fields.Single(f => f.Name == "allClientTargets"));
searchIL.Emit(OpCodes.Ldarg_1);
searchIL.Emit(OpCodes.Ldarg_0);
searchIL.Emit(OpCodes.Ldfld, jobs.Fields.Single(f => f.Name == "outListFindConnectionTargetByType2"));
searchIL.Emit(OpCodes.Call, UiMethod("FindTargets"));
searchIL.Emit(OpCodes.Ret);

var destination = jobs.Methods.Single(m => m.Name == "GetRandomCloseConnectionTarget" && m.Parameters.Count == 3);
var chooseIL = Replace(destination);
chooseIL.Emit(OpCodes.Ldarg_1);
chooseIL.Emit(OpCodes.Ldarg_2);
chooseIL.Emit(OpCodes.Ldarg_3);
chooseIL.Emit(OpCodes.Ldarg_0);
chooseIL.Emit(OpCodes.Ldfld, jobs.Fields.Single(f => f.Name == "selectedTargets"));
chooseIL.Emit(OpCodes.Call, UiMethod("ChooseDestination"));
chooseIL.Emit(OpCodes.Ret);

// The refresh event may run arbitrary game code. Restore the previous index before
// dispatching it, and on exceptions, so later queries always see the live database.
var indexType = helper.GetType("GameplayFixes/OfferIndex");
var offers = new FieldDefinition("currentOffers", FieldAttributes.Assembly, module.ImportReference(indexType));
database.Fields.Add(offers);
var generation = jobs.Methods.Single(m => m.Name == "CreateJobs");
var generationIL = generation.Body.GetILProcessor();
var generatorDB = jobs.Fields.Single(f => f.Name == "dDB");
var first = generation.Body.Instructions.First();
var eventCall = generation.Body.Instructions.Single(i => i.Operand is MethodReference mr && mr.Name == "SendEvent");
var eventStart = generation.Body.Instructions.Single(i => i.OpCode == OpCodes.Ldc_I4_S && (sbyte)i.Operand == 50).Previous;
if (eventStart.OpCode != OpCodes.Ldarg_0 || eventStart.Offset >= eventCall.Offset)
    throw new InvalidDataException("Unexpected job refresh event");
var savedIndex = new VariableDefinition(offers.FieldType);
generation.Body.Variables.Add(savedIndex);
foreach (var op in new[] {
    generationIL.Create(OpCodes.Ldarg_0), generationIL.Create(OpCodes.Ldfld, generatorDB),
    generationIL.Create(OpCodes.Ldfld, offers), generationIL.Create(OpCodes.Stloc, savedIndex),
    generationIL.Create(OpCodes.Ldarg_0), generationIL.Create(OpCodes.Ldfld, generatorDB),
    generationIL.Create(OpCodes.Ldarg_0), generationIL.Create(OpCodes.Ldfld, generatorDB),
    generationIL.Create(OpCodes.Ldfld, jobList),
    generationIL.Create(OpCodes.Newobj, module.ImportReference(indexType.Methods.Single(m => m.IsConstructor))),
    generationIL.Create(OpCodes.Stfld, offers)
}) generationIL.InsertBefore(first, op);
var exit = generationIL.Create(OpCodes.Leave, eventStart);
var restore = generationIL.Create(OpCodes.Ldarg_0);
foreach (var op in generation.Body.Instructions.Where(i => i.Operand == eventStart)) op.Operand = exit;
foreach (var op in new[] {
    exit, restore, generationIL.Create(OpCodes.Ldfld, generatorDB),
    generationIL.Create(OpCodes.Ldloc, savedIndex), generationIL.Create(OpCodes.Stfld, offers),
    generationIL.Create(OpCodes.Endfinally)
}) generationIL.InsertBefore(eventStart, op);
generation.Body.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally) {
    TryStart = first, TryEnd = restore, HandlerStart = restore, HandlerEnd = eventStart
});
var addJob = database.Methods.Single(m => m.Name == "AddJob");
var addIL = addJob.Body.GetILProcessor();
var added = addJob.Body.Instructions.Single(i => i.Operand is MethodReference mr && mr.Name == "Add").Next;
foreach (var op in new[] {
    addIL.Create(OpCodes.Ldarg_0), addIL.Create(OpCodes.Ldfld, offers),
    addIL.Create(OpCodes.Ldarg_1), addIL.Create(OpCodes.Call, UiMethod("RegisterOffer"))
}) addIL.InsertBefore(added, op);

foreach (var name in new[] { "GetJobCountOfStartByFreight", "GetJobsCountOfStartOfTrailer", "GetJobCountFromStartToEndOfTrailer" })
{
    var counter = database.Methods.Single(m => m.Name == name);
    var countIL = counter.Body.GetILProcessor();
    var start = counter.Body.Instructions.First();
    var indexed = indexType.Methods.Single(m => m.Name == (counter.Parameters.Count == 4 ? "Count" : "CountRoutes"));
    var query = new System.Collections.Generic.List<Instruction> {
        countIL.Create(OpCodes.Ldarg_0), countIL.Create(OpCodes.Ldfld, offers),
        countIL.Create(OpCodes.Brfalse, start), countIL.Create(OpCodes.Ldarg_0), countIL.Create(OpCodes.Ldfld, offers)
    };
    foreach (var argument in counter.Parameters) query.Add(countIL.Create(OpCodes.Ldarg, argument));
    if (counter.Parameters.Count == 4)
        query.Add(countIL.Create(name == "GetJobCountOfStartByFreight" ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0));
    query.Add(countIL.Create(OpCodes.Callvirt, module.ImportReference(indexed)));
    query.Add(countIL.Create(OpCodes.Ret));
    foreach (var op in query) countIL.InsertBefore(start, op);
}

// The trailer pivot cannot move during this scan. Read its world position once
// and use it for the original distance tests against the recorded waypoints.
var trailer = motion.Methods.Single(m => m.Name == "SetTrailerAngle");
var rotationIL = trailer.Body.GetILProcessor();
var pivot = trailer.Body.Instructions.Single(i => i.Operand is FieldReference f && f.Name == "trailerTarget");
var readPosition = pivot.Next;
var loop = trailer.Body.Instructions.Single(i => i.OpCode == OpCodes.Bgt && i.Operand == pivot.Previous);
if (readPosition.Operand is not MethodReference position || position.Name != "get_position")
    throw new InvalidDataException("Unexpected trailer pivot read");
var point = new VariableDefinition(position.ReturnType);
trailer.Body.Variables.Add(point);
var scanStart = trailer.Body.Instructions.Single(i => i.OpCode == OpCodes.Br &&
    i.Operand == loop.Previous.Previous);
rotationIL.InsertBefore(scanStart, rotationIL.Create(OpCodes.Ldarg_0));
rotationIL.InsertBefore(scanStart, rotationIL.Create(OpCodes.Ldfld, (FieldReference)pivot.Operand));
rotationIL.InsertBefore(scanStart, rotationIL.Create(OpCodes.Callvirt, position));
rotationIL.InsertBefore(scanStart, rotationIL.Create(OpCodes.Stloc, point));
pivot.Previous.OpCode = OpCodes.Ldloc;
pivot.Previous.Operand = point;
rotationIL.Remove(pivot);
rotationIL.Remove(readPosition);

// The converted player enters the loading screen without the splash animation
// that normally starts the title track. Do this once, after the pool is ready.
var pool = module.GetType("Cargo.MusicPool");
var poolStart = pool.Methods.Single(m => m.Name == "Start" && !m.HasParameters);
var manager = pool.Fields.Single(f => f.Name == "musicManager");
var musicType = manager.FieldType.Resolve();
var title = musicType.Methods.Single(m => m.Name == "GetCurrentMusicTitle" && !m.HasParameters);
var play = musicType.Methods.Single(m => m.Name == "Play" && m.Parameters.Count == 6);
var poolEnd = poolStart.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
if (!poolStart.Body.Instructions.Any(i => i.Operand is MethodReference mr && mr.Name == "InitMusicDictionary") ||
    !pool.Methods.Single(m => m.Name == "InitMusicDictionary").Body.Instructions.Any(i => i.Operand as string == "StartMenu") ||
    !play.Parameters.Skip(2).Select(a => a.Name).SequenceEqual(new[] { "isRandom", "fadeInOut", "loop", "usingPlaylist" }))
    throw new InvalidDataException("Unexpected startup music events");
var poolIL = poolStart.Body.GetILProcessor();
var empty = new MethodReference("IsNullOrEmpty", module.TypeSystem.Boolean, module.TypeSystem.String);
empty.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
foreach (var op in new[] {
    poolIL.Create(OpCodes.Ldarg_0), poolIL.Create(OpCodes.Ldfld, manager),
    poolIL.Create(OpCodes.Callvirt, title), poolIL.Create(OpCodes.Call, empty),
    poolIL.Create(OpCodes.Brfalse, poolEnd),
    poolIL.Create(OpCodes.Ldarg_0), poolIL.Create(OpCodes.Ldfld, manager),
    poolIL.Create(OpCodes.Ldstr, "StartMenu"), poolIL.Create(OpCodes.Ldnull),
    // There is nothing to fade out on the first frame. Keep the normal loop and mixer.
    poolIL.Create(OpCodes.Ldc_I4_0), poolIL.Create(OpCodes.Ldc_I4_0),
    poolIL.Create(OpCodes.Ldc_I4_1), poolIL.Create(OpCodes.Ldc_I4_0),
    poolIL.Create(OpCodes.Callvirt, play)
}) poolIL.InsertBefore(poolEnd, op);

// The road network contains hundreds of trigger helpers. The player
// never changes their debug flag. Skip Unity's per-camera managed dispatch
// for disabled gizmos, leaving the BoxCollider and every gameplay script live.
var gizmo = module.GetType("TriggerBoxGizmo");
var debugField = gizmo.Fields.Single(f => f.Name == "useOnRenderObject");
var draw = gizmo.Methods.Single(m => m.Name == "OnRenderObject");
var head = draw.Body.Instructions;
if (head[1].Operand != debugField || head[2].OpCode != OpCodes.Brtrue ||
    head[3].OpCode != OpCodes.Ret || gizmo.Methods.Any(m => m.Name == "Awake") ||
    module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody)
        .Any(m => m.Body.Instructions.Any(i => i.OpCode == OpCodes.Stfld && i.Operand == debugField)))
    throw new InvalidDataException("Unexpected trigger gizmo lifecycle");
var setter = module.GetMemberReferences().OfType<MethodReference>()
    .First(m => m.DeclaringType.FullName == "UnityEngine.Behaviour" && m.Name == "set_enabled");
var awakeGizmo = new MethodDefinition("Awake", MethodAttributes.Private | MethodAttributes.HideBySig, module.TypeSystem.Void);
gizmo.Methods.Add(awakeGizmo);
var setupGizmo = awakeGizmo.Body.GetILProcessor();
var endGizmo = setupGizmo.Create(OpCodes.Ret);
setupGizmo.Emit(OpCodes.Ldarg_0);
setupGizmo.Emit(OpCodes.Ldfld, debugField);
setupGizmo.Emit(OpCodes.Brtrue, endGizmo);
setupGizmo.Emit(OpCodes.Ldarg_0);
setupGizmo.Emit(OpCodes.Ldc_I4_0);
setupGizmo.Emit(OpCodes.Callvirt, setter);
setupGizmo.Append(endGizmo);

// The original achievement and loan listeners reprice the entire fleet
// several times per debit. Keep cash, finance history and events live.
var valuation = module.GetType("Cargo.Credits").Methods.Single(m => m.Name == "GetCompanyValue");
var totals = valuation.Body.Instructions;
var fleetSum = totals.Single(i => i.Operand is MethodReference mr && mr.Name == "GetFleetValue");
var depotSum = totals.Single(i => i.Operand is MethodReference mr && mr.Name == "GetDepotValue");
if (fleetSum.OpCode != OpCodes.Call || fleetSum.Previous.OpCode != OpCodes.Ldarg_1 ||
    fleetSum.Previous.Previous.OpCode != OpCodes.Ldarg_0 || fleetSum.Next.OpCode != OpCodes.Add ||
    fleetSum.Next.Next.OpCode != OpCodes.Ldarg_0 || fleetSum.Next.Next.Next.OpCode != OpCodes.Ldarg_1 ||
    fleetSum.Next.Next.Next.Next != depotSum || depotSum.Next.OpCode != OpCodes.Add ||
    depotSum.Next.Next.OpCode != OpCodes.Ret || valuation.Body.ExceptionHandlers.Any())
    throw new InvalidDataException("Unexpected company valuation");
fleetSum.Operand = UiMethod("CompanyAssets");
var valuationIL = valuation.Body.GetILProcessor();
while (fleetSum.Next.Next.OpCode != OpCodes.Ret) valuationIL.Remove(fleetSum.Next.Next);

foreach (var (billOwner, name) in new[] {
    ("Cargo.TruckManager", "WeeklyTruckTrailerRunningCosts"),
    ("Cargo.DriverManager", "PayOutSalaries"),
    ("Cargo.DepotManager", "WeeklyDepotRent")
})
{
    var charge = module.GetType(billOwner).Methods.Single(m => m.Name == name && !m.HasParameters);
    var billBody = charge.Body;
    var startBill = billBody.Instructions.First();
    var doneBill = billBody.Instructions.Single(i => i.OpCode == OpCodes.Ret);
    if (doneBill != billBody.Instructions.Last() || charge.ReturnType.MetadataType != MetadataType.Void ||
        !billBody.Instructions.Any(i => i.Operand is MethodReference mr && mr.Name == "Decrease"))
        throw new InvalidDataException("Unexpected billing loop " + name);
    var billIL = billBody.GetILProcessor();
    billIL.InsertBefore(startBill, billIL.Create(OpCodes.Call, UiMethod("BeginBill")));
    var cleanup = billIL.Create(OpCodes.Call, UiMethod("EndBill"));
    var billExit = billIL.Create(OpCodes.Ret);
    doneBill.OpCode = OpCodes.Leave;
    doneBill.Operand = billExit;
    billIL.Append(cleanup);
    billIL.Emit(OpCodes.Endfinally);
    billIL.Append(billExit);
    billBody.ExceptionHandlers.Add(new ExceptionHandler(ExceptionHandlerType.Finally) {
        TryStart = startBill, TryEnd = cleanup, HandlerStart = cleanup, HandlerEnd = billExit
    });
}

// Go directly to the standard closed/open check for routine notices.
// The saved popup preference applies to every other message, including
// breakdowns, deliveries, licences and mission events.
var news = module.GetType("Cargo.NewstickerManager").Methods.Single(m => m.Name == "OnCreateNewstickerItem");
var flag = news.Body.Instructions.Single(i => (i.Operand as string) == "GameSettings_AutoOpenNewsticker");
var testOpen = flag.Next.Next.Next.Next;
var enterNews = flag.Previous.Previous;
if (enterNews.OpCode != OpCodes.Ldarg_0 || flag.Previous.Operand is not FieldReference saveManager ||
    saveManager.Name != "saveGameManager" || flag.Next.Next.Operand is not MethodReference getSetting ||
    getSetting.Name != "GetValue" || testOpen.OpCode != OpCodes.Ble_Un ||
    testOpen.Operand is not Instruction checkTicker || checkTicker.Operand as string != "Newsticker" ||
    news.Body.Variables[0].VariableType.Name != "NewstickerItemData")
    throw new InvalidDataException("Unexpected ticker preference");
var newsIL = news.Body.GetILProcessor();
// Both the full-history and append paths land directly on this instruction.
enterNews.OpCode = OpCodes.Ldloc_0;
newsIL.InsertBefore(flag.Previous, newsIL.Create(OpCodes.Ldarg_0));
newsIL.InsertBefore(flag.Previous, newsIL.Create(OpCodes.Ldfld, news.DeclaringType.Fields.Single(f => f.Name == "dDB")));
newsIL.InsertBefore(flag.Previous, newsIL.Create(OpCodes.Call, UiMethod("CountRoutineNotice")));
newsIL.InsertBefore(flag.Previous, newsIL.Create(OpCodes.Brtrue, checkTicker));
newsIL.InsertBefore(flag.Previous, newsIL.Create(OpCodes.Ldarg_0));

// Constrain the fast path to the HUD clock. Keep TMP's backing string and
// parse flag in sync for the next resize, language change or full layout.
var dateSetter = hud.Body.Instructions.Single(i => i.Operand is MethodReference mr && mr.Name == "set_text");
var tmp = module.GetType("TMPro.TMP_Text");
var setDate = new MethodDefinition("SetFleetClock", MethodAttributes.Assembly | MethodAttributes.HideBySig, module.TypeSystem.Void);
setDate.Parameters.Add(new ParameterDefinition(module.TypeSystem.String));
tmp.Methods.Add(setDate);
var dateIL = setDate.Body.GetILProcessor();
var redrawDate = dateIL.Create(OpCodes.Ldarg_0);
dateIL.Emit(OpCodes.Ldarg_0);
dateIL.Emit(OpCodes.Ldarg_1);
dateIL.Emit(OpCodes.Call, UiMethod("RefreshDigits"));
dateIL.Emit(OpCodes.Brfalse, redrawDate);
dateIL.Emit(OpCodes.Ldarg_0);
dateIL.Emit(OpCodes.Ldarg_1);
dateIL.Emit(OpCodes.Stfld, tmp.Fields.Single(f => f.Name == "m_text"));
dateIL.Emit(OpCodes.Ldarg_0);
dateIL.Emit(OpCodes.Ldc_I4_1);
dateIL.Emit(OpCodes.Stfld, tmp.Fields.Single(f => f.Name == "m_isInputParsingRequired"));
dateIL.Emit(OpCodes.Ret);
dateIL.Append(redrawDate);
dateIL.Emit(OpCodes.Ldarg_1);
dateIL.Emit(OpCodes.Callvirt, (MethodReference)dateSetter.Operand);
dateIL.Emit(OpCodes.Ret);
dateSetter.Operand = setDate;

// The offline Steam path skips the language switches in InitGameStart.Start.
// Select the bundle before Localization.Awake loads the initial text and fonts.
var localization = module.GetType("Deck13HH.Localization.Localization");
var awake = localization.Methods.Single(m => m.Name == "Awake" && !m.HasParameters);
var init = awake.Body.Instructions.Single(i => i.Operand is MethodReference mr &&
    mr.DeclaringType == localization && mr.Name == "Init");
var defaultLanguage = localization.Fields.Single(f => f.Name == "defaultLanguage" && f.FieldType.FullName == "System.String");
var initIL = awake.Body.GetILProcessor();
foreach (var op in new[] {
    initIL.Create(OpCodes.Ldarg_0), initIL.Create(OpCodes.Ldarg_0),
    initIL.Create(OpCodes.Ldfld, defaultLanguage), initIL.Create(OpCodes.Call, UiMethod("StartupLanguage")),
    initIL.Create(OpCodes.Stfld, defaultLanguage)
}) initIL.InsertBefore(init, op);

// Use the verified profile bundle for startup and for later in-game language changes.
var loadBundle = localization.Methods.Single(m => m.Name == "LoadLocaFromAssetBundle" && m.Parameters.Count == 1);
var setPath = loadBundle.Body.Instructions.Single(i => i.OpCode == OpCodes.Stfld &&
    i.Operand is FieldReference field && field.Name == "assetBundleFolder");
var bundleIL = loadBundle.Body.GetILProcessor();
bundleIL.InsertBefore(setPath, bundleIL.Create(OpCodes.Ldarg_1));
bundleIL.InsertBefore(setPath, bundleIL.Create(OpCodes.Call, UiMethod("LanguagePath")));

// The game may apply a saved or Steam language again later in startup.
var languageStart = module.GetType("Cargo.InitGameStart").NestedTypes
    .Single(t => t.Name.StartsWith("<Start>")).Methods.Single(m => m.Name == "MoveNext");
var loadLanguage = languageStart.Body.Instructions.Where(i => i.Operand is MethodReference mr &&
    mr.DeclaringType.FullName == "Deck13HH.Localization.Localization" && mr.Name == "SetLanguage").ToArray();
if (loadLanguage.Length != 4) throw new InvalidDataException("Unexpected languageStart language selection");
var languageStartIL = languageStart.Body.GetILProcessor();
foreach (var call in loadLanguage)
    languageStartIL.InsertBefore(call, languageStartIL.Create(OpCodes.Call, UiMethod("StartupLanguage")));

// Some converted controls require explicit transitions. Preserve game
// events and window parameters, including the sandbox balancing dialog.
var presentation = helper.GetType("ConvertedPresentation");
MethodReference Present(string name) => module.ImportReference(presentation.Methods.Single(m => m.Name == name));
MethodDefinition ScreenMethod(string type, string name) =>
    module.GetType("Cargo." + type).Methods.Single(m => m.Name == name && m.HasBody);
void AfterScreenCall(MethodDefinition method, Instruction anchor, string name, bool passState = false)
{
    var edit = method.Body.GetILProcessor();
    var self = edit.Create(OpCodes.Ldarg_0);
    edit.InsertAfter(anchor, self);
    if (passState)
    {
        var stateIndex = edit.Create(OpCodes.Ldloc_1);
        edit.InsertAfter(self, stateIndex);
        self = stateIndex;
    }
    edit.InsertAfter(self, edit.Create(OpCodes.Call, Present(name)));
}

// Finalize the cab before Move positions the trailer from its front joint.
// Earlier frames can skip several waypoints at accelerated simulation speeds.
var endOfDrive = movement.Body.Instructions.Single(i => i.Operand is MethodReference mr &&
    mr.Name == "LookRotation" && i.Next.Operand is MethodReference setter && setter.Name == "set_rotation").Next;
var couple = endOfDrive.Next;
if (couple.OpCode != OpCodes.Ldarg_0 || couple.Next.Operand is not FieldReference hitch || hitch.Name != "clutchedTrailer")
    throw new InvalidDataException("Unexpected arrival hitch placement");
moveIL.InsertBefore(couple, moveIL.Create(OpCodes.Ldloc, bodyTransform));
moveIL.InsertBefore(couple, moveIL.Create(OpCodes.Ldarg_0));
moveIL.InsertBefore(couple, moveIL.Create(OpCodes.Ldfld, pathField));
moveIL.InsertBefore(couple, moveIL.Create(OpCodes.Ldfld, vectorPath));
foreach (var field in new[] { "yOffset", "nextWaypointDistance", "truckData", "terrainManager" })
{
    moveIL.InsertBefore(couple, moveIL.Create(OpCodes.Ldarg_0));
    moveIL.InsertBefore(couple, moveIL.Create(OpCodes.Ldfld, motion.Fields.Single(f => f.Name == field)));
}
moveIL.InsertBefore(couple, moveIL.Create(OpCodes.Call, Present("AlignLoadingBay")));

// A busy bay fades in the next truck, then skips the normal visibility
// restore on the departing rig. Its timed load can still have disabled
// cargo renderers. Run both existing paths when releasing a truck.
var release = motion.Methods.Single(m => m.Name == "WaitForLoadingZoneAnimationFinish" && m.Parameters.Count == 2);
var releaseCode = release.Body.Instructions;
var skipRestore = releaseCode.Single(i => i.Operand is MethodReference mr &&
    mr.DeclaringType.Name == "TrailerController" && mr.Name == "FadeIn").Next;
var restoreTrailer = releaseCode.Single(i => i.Operand is MethodReference mr &&
    mr.DeclaringType.Name == "TrailerController" && mr.Name == "FadeInImmediate");
if (skipRestore.OpCode != OpCodes.Br || skipRestore.Operand != restoreTrailer.Next ||
    skipRestore.Next.OpCode != OpCodes.Ldarg_0 ||
    !releaseCode.Any(i => i.OpCode == OpCodes.Ble && i.Operand == skipRestore.Next))
    throw new InvalidDataException("Unexpected loading bay release branch");
skipRestore.OpCode = OpCodes.Nop;
skipRestore.Operand = null;

// Preserve the controller's original vertex palette call. Bind the converted
// atlas to the same vehicle on creation and whenever its owner changes.
foreach (var typeName in new[] { "TruckController", "TrailerController" })
{
    var colors = ScreenMethod(typeName, "SetColors");
    var end = colors.Body.Instructions.Single(i => i.OpCode == OpCodes.Ret);
    var editor = colors.Body.GetILProcessor();
    if (colors.Parameters.Count != 2 || colors.Parameters.Any(p => p.ParameterType.FullName != "UnityEngine.Color") ||
        !colors.Body.Instructions.Any(i => i.Operand is MethodReference mr && mr.Name == "SetRGBAChannels"))
        throw new InvalidDataException("Unexpected vehicle palette method in " + typeName);
    editor.InsertBefore(end, editor.Create(OpCodes.Ldarg_0));
    editor.InsertBefore(end, editor.Create(OpCodes.Ldarg_1));
    editor.InsertBefore(end, editor.Create(OpCodes.Ldarg_2));
    editor.InsertBefore(end, editor.Create(OpCodes.Call, Present("RoadVehicle")));
}

// The return leg is chosen by SetTruckToNextJob after unloading. Only run
// the optional dispatcher here, never when a missing job clears the truck.
var arrived = ScreenMethod("TruckController", "TruckReachedDestination");
var delivery = arrived.Body.Instructions.Single(i => i.OpCode == OpCodes.Stfld &&
    i.Operand is FieldReference field && field.Name == "LoadsAtEnd" &&
    i.Next.OpCode == OpCodes.Ldarg_1 && i.Next.Next.OpCode == OpCodes.Ldc_I4_0 &&
    i.Next.Next.Next.Operand is FieldReference cargo && cargo.Name == "LoadedLoads");
if (arrived.Body.Variables[0].VariableType.Name != "JobData" ||
    arrived.Parameters.Single().ParameterType.Name != "TruckData")
    throw new InvalidDataException("Unknown unloading method");
var unloadIL = arrived.Body.GetILProcessor();
var endUnload = delivery.Next.Next.Next;
void AppendUnload(Instruction next)
{
    unloadIL.InsertAfter(endUnload, next);
    endUnload = next;
}
AppendUnload(unloadIL.Create(OpCodes.Ldarg_1));
AppendUnload(unloadIL.Create(OpCodes.Ldloc_0));
foreach (string fieldName in new[] { "dDB", "sDB", "jobFactory" })
{
    AppendUnload(unloadIL.Create(OpCodes.Ldarg_0));
    AppendUnload(unloadIL.Create(OpCodes.Ldfld, arrived.DeclaringType.Fields.Single(f => f.Name == fieldName)));
}
var dispatch = helper.GetType("ConvertedDispatcher").Methods.Single(m => m.Name == "OnUnload");
AppendUnload(unloadIL.Create(OpCodes.Call, module.ImportReference(dispatch)));

// The converted player's default environment level is two. Include the
// existing large boulder groups at this level. Keep low-detail modes intact.
var rockOptions = ScreenMethod("OptionsRockController", "SetRocks");
var rockList = rockOptions.Body.Instructions.Single(i =>
    i.Operand is FieldReference field && field.Name == "LargeGraniteRock002");
var rockThreshold = rockOptions.Body.Instructions.Single(i =>
    i.Offset > rockList.Offset && i.OpCode == OpCodes.Ldc_I4_3 && i.Next.OpCode == OpCodes.Clt);
rockThreshold.OpCode = OpCodes.Ldc_I4_2;

var newGame = ScreenMethod("MainScreen", "OpenNewGame");
var shortcut = newGame.Body.Instructions.Single(i => i.Operand is MethodReference mr &&
    mr.DeclaringType.Name == "WorldCompat" && mr.Name == "OpenCompany");
shortcut.Operand = Present("NewGame");
var goBack = ScreenMethod("MainScreen", "OpenMainscreenSigns");
if (goBack.Body.Instructions.Count(i => i.Operand is string s && s == "play_drive_backward") != 1)
    throw new InvalidDataException("Unexpected main screen navigation");
goBack.Body = new MethodBody(goBack);
var backSigns = goBack.Body.GetILProcessor();
backSigns.Emit(OpCodes.Ldarg_0);
backSigns.Emit(OpCodes.Call, Present("MainMenu"));
backSigns.Emit(OpCodes.Ret);

var enterMenu = ScreenMethod("MainScreen", "OnWindowOpen");
AfterScreenCall(enterMenu, enterMenu.Body.Instructions.Single(i =>
    i.Operand is MethodReference mr && mr.Name == "CheckCamera"), "ResetSigns", true);
var companyOpen = ScreenMethod("MenuCreateCompany", "OnWindowOpen");
AfterScreenCall(companyOpen, companyOpen.Body.Instructions.Single(i =>
    i.Operand is MethodReference mr && mr.Name == "Refresh"), "Company");
var playerRefresh = ScreenMethod("MenuCreateCompanyPlayer", "Refresh");
AfterScreenCall(playerRefresh, playerRefresh.Body.Instructions.Single(i =>
    i.Operand is MethodReference mr && mr.Name == "SetCompanyLogo"), "RefreshPaint");
var choiceOpen = ScreenMethod("MenuStartChoicesConcessions", "OnWindowOpen");
AfterScreenCall(choiceOpen, choiceOpen.Body.Instructions.Single(i =>
    i.OpCode == OpCodes.Stfld && i.Operand is FieldReference f && f.Name == "playerData"), "Choices");

var balancingOpen = ScreenMethod("MenuCustomizeBalancing", "OnWindowOpen");
AfterScreenCall(balancingOpen, balancingOpen.Body.Instructions.Single(i =>
    i.OpCode == OpCodes.Stfld && i.Operand is FieldReference f && f.Name == "settingsChanged"), "Balancing");

var loadingStart = ScreenMethod("LoadingScreenDefault", "Awake");
var loadingIL = loadingStart.Body.GetILProcessor();
loadingIL.InsertBefore(loadingStart.Body.Instructions.First(), loadingIL.Create(OpCodes.Call, Present("BeginLoading")));

var place = ScreenMethod("WindowHandler", "OnPlaceHQDone");
// Keep the route progress screen. CompleteOffice waits for the last car.
if (place.Body.Instructions.Count(i => i.OpCode == OpCodes.Call &&
    i.Operand is MethodReference mr && mr.DeclaringType.Name == "WorldCompat" && mr.Name == "BeginRouteScreen") != 1)
    throw new InvalidOperationException("Missing or ambiguous route progress hook");
AfterScreenCall(place, place.Body.Instructions.Single(i =>
    i.OpCode == OpCodes.Stfld && i.Operand is FieldReference f && f.Name == "onlyOnceAfterOnPlaceHQDone"), "BuildOffice");
var loaded = ScreenMethod("WindowHandler", "OnLoadGameFinish");
AfterScreenCall(loaded, loaded.Body.Instructions.Single(i =>
    i.OpCode == OpCodes.Stfld && i.Operand is FieldReference f && f.Name == "onlyOnceAfterOnPlaceHQDone"), "RestoreOffice");
var rankOpen = ScreenMethod("MenuLevelUpRank", "OnWindowOpen");
AfterScreenCall(rankOpen, rankOpen.Body.Instructions.Single(i =>
    i.Operand is MethodReference mr && mr.Name == "SetTrigger"), "ShowRank");
var rankConfirm = ScreenMethod("MenuLevelUpRank", "OnButtonClose");
AfterScreenCall(rankConfirm, rankConfirm.Body.Instructions.Single(i =>
    i.Operand is MethodReference mr && mr.Name == "set_interactable"), "ConfirmRank");
menuIL.InsertBefore(showMenu, menuIL.Create(OpCodes.Call, Present("Lighting")));


// The Windows player routes VideoPlayer.Play through Media Foundation, which
// is unavailable on the ARM64 host. Use the story screen's regular in-world
// background for the introduction too. Keep all dialogue and event callbacks.
foreach (var entry in new[] { ("OnWindowOpen", OpCodes.Ble), ("Refresh", OpCodes.Bgt) })
{
    var storyMethod = ScreenMethod("MenuStory", entry.Item1);
    var threshold = storyMethod.Body.Instructions.Single(i =>
        i.OpCode == OpCodes.Ldc_I4_S && (sbyte)i.Operand == 108 &&
        i.Previous.Operand is FieldReference field && field.Name == "storyID" &&
        i.Next.OpCode == entry.Item2);
    if (!storyMethod.Body.Instructions.Any(i => i.Operand is FieldReference f && f.Name == "storyBG01"))
        throw new InvalidDataException("Unexpected story backgrounds");
    // All valid story IDs are positive. Zero closes the screen on entry.
    threshold.Operand = (sbyte)0;
}

// MovieTexture was removed from Unity's serializer. Two obsolete public
// fields still occupy PPtr slots in the scene. Retain the slots so that
// avatar, label and button references are read at their proper offsets.
var storyType = module.GetType("Cargo.MenuStory");
var objectSlot = module.GetTypeReferences().First(t => t.FullName == "UnityEngine.Object");
foreach (string name in new[] { "movieTexture1", "movieTexture2" })
{
    var slot = storyType.Fields.Single(f => f.Name == name && f.IsPublic &&
        f.FieldType.FullName == "UnityEngine.MovieTexture");
    if (storyType.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
        .Any(i => i.Operand is FieldReference field && field.Name == name))
        throw new InvalidDataException("The legacy movie slot is still in use");
    slot.FieldType = objectSlot;
}

var campaignOpen = ScreenMethod("MainScreen", "OpenCampaign");
AfterScreenCall(campaignOpen, campaignOpen.Body.Instructions.Single(i =>
    i.Operand is MethodReference mr && mr.Name == "CloseWindow"), "HideCampaignMenu");
var storyOpen = ScreenMethod("MenuStory", "OnWindowOpen");
AfterScreenCall(storyOpen, storyOpen.Body.Instructions.Single(i =>
    i.Operand is MethodReference mr && mr.Name == "Refresh"), "StoryButton");

module.Write(args[1]);
