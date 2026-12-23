using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.IO;
using System.Reflection.Emit;
using HarmonyLib;
using ModLoader;
using ModLoader.Helpers;
using SFS;
using SFS.Builds;
using SFS.Career;
using SFS.IO;
using SFS.Input;
using SFS.Parts;
using SFS.Parts.Modules;
using SFS.Translations;
using SFS.UI;
using SFS.Variables;
using SFS.World;
using SFS.World.Maps;
using SFS.WorldBase;
using UnityEngine;
using UnityEngine.UI;
using ModGUIButton = SFS.UI.ModGUI.Button;
using ModGUIBuilder = SFS.UI.ModGUI.Builder;

namespace AstronautMod
{
    [HarmonyPatch(typeof(DevSettings), "get_DisableAstronauts")]
    public class Patch_DisableAstronauts
    {
        static bool Prefix(ref bool __result)
        {
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(AstronautState), "Awake")]
    public class Patch_AstronautState_Awake
    {
        static bool Prefix(AstronautState __instance)
        {
            if (AstronautState.main != null && AstronautState.main != __instance)
            {
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(AstronautState), "CreateAstronaut")]
    public class Patch_AstronautState_CreateAstronaut
    {
        static bool Prefix(AstronautState __instance, string astronautName)
        {
            try
            {
                astronautName = Regex.Replace(astronautName ?? "", @"[^\p{L}\p{N} ]", "");
                astronautName = astronautName.Trim();

                if (astronautName == "")
                {
                    Menu.read.Open(() => Loc.main.Invalid_Astronaut_Name);
                    return false;
                }

                if (__instance.state == null)
                    __instance.state = new WorldSave.Astronauts();
                if (__instance.state.astronauts == null)
                    __instance.state.astronauts = new List<WorldSave.Astronauts.Data>();
                if (__instance.state.crew_World == null)
                    __instance.state.crew_World = new List<WorldSave.Astronauts.Crew_World>();

                if (__instance.GetAstronautByName(astronautName) != null)
                {
                    Menu.read.Open(() => Loc.main.Astronaut_Already_Exists);
                    return false;
                }

                __instance.state.astronauts.Add(
                    new WorldSave.Astronauts.Data(astronautName, alive: true));

                RosterPersistence.SaveEdit();

                return false; // 跳过原方法
            }
            catch (Exception e)
            {
                ModLogger.ErrorOnce("Create astronaut", e);
                return false;
            }
        }
    }

    // 解雇宇航员后同样需要立即落盘，否则重载场景时会"复活"
    [HarmonyPatch(typeof(AstronautState), "FireAstronaut")]
    public class Patch_AstronautState_FireAstronaut
    {
        static bool Prefix(AstronautState __instance, string astronautName)
        {
            if (string.IsNullOrEmpty(astronautName) || __instance.state?.astronauts == null) return false;
            var status = NativeAstronautUI.SafeGetAstronautState(astronautName);
            if (status != AstronautState.State.Available && status != AstronautState.State.Deceased) return false;
            if (__instance.state.astronauts.RemoveAll(a => a?.astronautName == astronautName) > 0)
                RosterPersistence.SaveEdit();
            return false;
        }
    }

    [HarmonyPatch(typeof(HubManager), "UpdatePersistent")]
    public class Patch_HubManager_UpdatePersistent
    {
        static void Prefix()
        {
            try
            {
                if (HubManager.main == null || AstronautState.main == null) return;
                if (AstronautState.main.state == null) return;

                FieldInfo field = typeof(HubManager).GetField("state",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                WorldSave hubSave = field?.GetValue(HubManager.main) as WorldSave;
                if (hubSave == null) return;

                hubSave.astronauts = AstronautState.main.state;

            }
            catch (Exception e)
            {
                ModLogger.ErrorOnce("HubManager.UpdatePersistent sync", e);
            }
        }
    }

    [HarmonyPatch(typeof(AstronautState), "Start")]
    public class Patch_AstronautState_Start
    {
        static bool Prefix()
        {
            return false;
        }
    }

    [HarmonyPatch(typeof(Astronaut_EVA), "StartDeathAnimation")]
    public class Patch_EVA_DeathAnimation
    {
        static bool Prefix(Astronaut_EVA __instance, float startTime)
        {
            // 碰撞承受倍率 > 1 时，低于「原生致命速度 × 倍率」的坠落不再死亡，只摔个踉跄
            // 原生判定：局部速度 x>30 或 -y>15 判死（OnFixedUpdate 内联，无法直接改阈值）
            try
            {
                float tolerance = AstronautTuning.ImpactTolerance;
                if (tolerance > 1.0001f && __instance != null && __instance.rb2d != null &&
                    !SandboxSettings.main.settings.unbreakableParts)
                {
                    double speed = WorldView.ToGlobalVelocity(__instance.rb2d.linearVelocity).magnitude;
                    if (speed <= 15.0 * tolerance)
                    {
                        __instance.rb2d.linearVelocity = Vector2.zero;
                        __instance.rb2d.angularVelocity = 0f;
                        __instance.SetRagdoll(enabled: true);
                        return false;   // 免死
                    }
                }
            }
            catch (Exception e)
            {
                ModLogger.ErrorOnce("EVA impact tolerance", e);
            }

            if (AstronautManager.main == null || AstronautManager.main.fadeToBlack == null)
            {

                try
                {
                    __instance.astronaut.alive = false;
                }
                catch (Exception e)
            {
                ModLogger.ErrorOnce("AstronautModMain.cs line 1765", e);
            }
                AstronautManager.DestroyEVA(__instance, death: true);
                return false; // 跳过原 StartDeathAnimation
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(AstronautMenu), "Start")]
    public class Patch_AstronautMenu_Start
    {
        static bool Prefix() { return false; }
    }

    [HarmonyPatch(typeof(AstronautMenu), "Update")]
    public class Patch_AstronautMenu_Update
    {
        static bool Prefix() { return false; }
    }

    [HarmonyPatch(typeof(AstronautMenu), "OnOpen")]
    public class Patch_AstronautMenu_OnOpen
    {
        static bool Prefix() { return false; }
    }

    [HarmonyPatch(typeof(AstronautMenu), "OnClose")]
    public class Patch_AstronautMenu_OnClose
    {
        static bool Prefix() { return false; }
    }

    [HarmonyPatch(typeof(AstronautMenu), "DrawList")]
    public class Patch_AstronautMenu_DrawList
    {
        static bool Prefix() { return false; }
    }

    [HarmonyPatch(typeof(AstronautMenu), "CreateAstronaut")]
    public class Patch_AstronautMenu_CreateAstronaut
    {
        static bool Prefix()
        {
            NativeAstronautUI.OpenCreateDialog(false);
            return false;
        }
    }

    [HarmonyPatch(typeof(AstronautMenu), "FireAstronaut")]
    public class Patch_AstronautMenu_FireAstronaut
    {
        static bool Prefix() { return false; }
    }

    [HarmonyPatch(typeof(AstronautMenu), "OpenMenu")]
    public class Patch_AstronautMenu_OpenMenu
    {
        static bool Prefix(AstronautMenu __instance, CrewModule.Seat seat, Action redrawSeat)
        {
            NativeAstronautUI.ShowMenu(seat, redrawSeat);
            return false;
        }
    }

    [HarmonyPatch(typeof(CrewModule.Seat), "Board")]
    public class Patch_Seat_Board_SaveFuel
    {
        static void Postfix(CrewModule.Seat __instance, string astronautName, double fuelPercent)
        {
            try
            {
                CrewLifecycle.Register(astronautName, __instance);
                if (!__instance.externalSeat)
                {
                    NativeAstronautUI.savedInternalFuel[astronautName] = fuelPercent;
                }
            }
            catch (Exception e)
            {
                ModLogger.ErrorOnce("AstronautModMain.cs line 1986", e);
            }
        }
    }

    [HarmonyPatch(typeof(CrewModule), "EVA_Exit")]
    public class Patch_CrewModule_EVA_Exit_Fuel
    {
        static bool Prefix(CrewModule __instance, CrewModule.Seat seat)
        {
            try
            {
                string name = seat?.astronaut?.Value;
                if (string.IsNullOrEmpty(name) || __instance.Rocket == null || AstronautManager.main == null ||
                    AstronautManager.main.astronautPrefab == null || AstronautState.main == null ||
                    AstronautState.main.GetAstronautByName(name)?.alive != true)
                {
                    ModLogger.Warning("EVA unavailable: missing astronaut, rocket or EVA prefab");
                    return false;
                }
                if (!PlanetSurfaceHelper.IsSolidPlanet(__instance))
                {
                    Menu.read.Open(() => "Cannot perform EVA on a gas giant — no solid surface to walk on!");
                    return false;
                }

                NativeAstronautUI.exitingAstronaut = name;
                if (ModSettings.main != null && ModSettings.main.settings?.evaFullFuelOnEVA == true)
                    NativeAstronautUI.pendingFuelOverride = 1.0;
                else if (!seat.externalSeat && NativeAstronautUI.savedInternalFuel.TryGetValue(name, out double fuel))
                    NativeAstronautUI.pendingFuelOverride = fuel;
            }
            catch (Exception e)
            {
                ModLogger.ErrorOnce("AstronautModMain.cs line 2017", e);
                return false;
            }
            return true;
        }

        static void Finalizer()
        {
            NativeAstronautUI.exitingAstronaut = null;
            NativeAstronautUI.pendingFuelOverride = null;
        }
    }

    [HarmonyPatch(typeof(AstronautManager), "SpawnEVA")]
    public class Patch_AstronautManager_SpawnEVA_Fuel
    {
        static void Prefix(string astronautName, ref double fuelPercent)
        {
            if (astronautName == NativeAstronautUI.exitingAstronaut && NativeAstronautUI.pendingFuelOverride.HasValue)
            {
                fuelPercent = NativeAstronautUI.pendingFuelOverride.Value;
                NativeAstronautUI.pendingFuelOverride = null;
            }
        }

        static void Postfix(Astronaut_EVA __result)
        {
            try
            {

                EVAControlRecovery.Attach(__result);
            }
            catch (Exception e)
            {
                ModLogger.ErrorOnce("AstronautModMain.cs line 2044", e);
            }
        }
    }

    [HarmonyPatch(typeof(Rocket), "UseParts")]
    public class Patch_Rocket_UseParts
    {
        static HashSet<int> patchedParts = new HashSet<int>();

        // Bug 4: 世界场景中按绑定键（默认 Alt + 左键）点击太空舱可直接打开乘员菜单。
        // 绑定来自 ModSettings，可在游戏设置 → Keybindings 里自定义。
        internal static bool IsCrewMenuBindingActive()
        {
            try
            {
                ModSettings.Data s = ModSettings.main?.settings;
                if (s == null) return false;

                bool modOk = s.crewMenuModifier switch
                {
                    1 => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
                    2 => Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl),
                    3 => Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt),
                    _ => true,
                };

                // 主键为左键时（默认）：UseParts 本身由左键触发，只需判定修饰键
                if (s.crewMenuKey == KeyCode.Mouse0)
                    return modOk;
                return modOk && (Input.GetKey(s.crewMenuKey) || Input.GetKeyDown(s.crewMenuKey));
            }
            catch
            {
                return false;
            }
        }

        public static void ClearPatchedParts()
        {
            patchedParts.Clear();
        }

        static bool Prefix(bool fromStaging, (Part, PolygonData)[] regions, out bool __state)
        {
            __state = false;
            try
            {
                if (regions == null || regions.Length == 0)
                    return true;

                // Bug 4: 已自带 action 的太空舱点击只会触发 action 世界场景里永远打不开乘员菜单
                // 这里提供绑定键（默认 Alt + 左键）+ 点击的强制入口（不触发原 action）
                if (!fromStaging && IsCrewMenuBindingActive())
                {
                    bool opened = false;
                    foreach (var region in regions)
                    {
                        Part part = region.Item1;
                        if (part == null) continue;
                        CrewModule[] crewModules = part.GetModules<CrewModule>();
                        if (crewModules == null || crewModules.Length == 0) continue;
                        crewModules[0].OpenPartMenu(canBoardWorld: true);
                        opened = true;
                    }
                    if (opened)
                    {
                        __state = true;
                        return false; // 跳过本次 action 触发
                    }
                }

                foreach (var region in regions)
                {
                    Part part = region.Item1;
                    if (part == null || part.onPartUsed == null || part.onPartUsed.GetPersistentEventCount() > 0) continue;

                    int id = part.GetInstanceID();
                    if (patchedParts.Contains(id)) continue;

                    DetachModule[] detachModules = part.GetModules<DetachModule>();
                    if (detachModules != null && detachModules.Length > 0)
                    {
                        DetachModule dm = detachModules[0];
                        part.onPartUsed.AddListener((UsePartData data) =>
                        {
                            try { dm.Detach(data); }
                            catch (Exception e)
            {
                ModLogger.ErrorOnce("AstronautModMain.cs line 2093", e);
            }
                        });
                        patchedParts.Add(id);
                    }

                    SplitModule[] splitModules = part.GetModules<SplitModule>();
                    if (splitModules != null && splitModules.Length > 0)
                    {
                        SplitModule sm = splitModules[0];
                        part.onPartUsed.AddListener((UsePartData data) =>
                        {
                            try { sm.Split(data); }
                            catch (Exception e)
            {
                ModLogger.ErrorOnce("AstronautModMain.cs line 2108", e);
            }
                        });
                        patchedParts.Add(id);
                    }
                }
                return true;
            }
            catch (Exception e)
            {

                return true;
            }
        }

        static void Postfix(bool fromStaging, (Part, PolygonData)[] regions,
            ref UsePartData[] __result, bool __state)
        {
            if (__state) return;
            try
            {
                if (regions == null) return;

                // PC 部件无持久化事件 原 UseParts 会跳过它们
                // 手动用结果数据调用 onPartUsed
                if (__result != null && __result.Length == regions.Length)
                {
                    for (int i = 0; i < regions.Length; i++)
                    {
                        Part part = regions[i].Item1;
                        if (part == null || part.onPartUsed == null) continue;

                        int eventCount = part.onPartUsed.GetPersistentEventCount();
                        if (eventCount == 0)
                        {
                            part.onPartUsed.Invoke(__result[i]);
                        }
                    }
                }

                if (fromStaging) return;

                foreach (var region in regions)
                {
                    Part part = region.Item1;
                    if (part == null) continue;

                    CrewModule[] crewModules = part.GetModules<CrewModule>();
                    if (crewModules == null || crewModules.Length == 0) continue;

                    int eventCount = (part.onPartUsed != null)
                        ? part.onPartUsed.GetPersistentEventCount() : 0;
                    if (eventCount == 0)
                    {
                        crewModules[0].OpenPartMenu_Seats();
                    }
                }
            }
            catch (Exception e)
            {
                ModLogger.ErrorOnce("AstronautModMain.cs line 2167", e);
            }
        }
    }

    [HarmonyPatch(typeof(CrewModule), "OpenPartMenu")]
    public class Patch_CrewModule_OpenPartMenu
    {
        static bool Prefix(CrewModule __instance, bool canBoardWorld)
        {
            try
            {
                if (BuildManager.main == null)
                {
                    AttachableStatsMenu menu = UnityEngine.Object.FindObjectOfType<AttachableStatsMenu>(includeInactive: true);
                    if (menu == null)
                    {

                        SeatMenuFallback.Show(__instance, canBoardWorld);
                        return false;
                    }
                }
                return true; // 让原方法运行
            }
            catch (Exception e)
            {

                return true;
            }
        }
    }

    [HarmonyPatch(typeof(CrewModule), "OpenPartMenu_Seats")]
    public class Patch_CrewModule_OpenPartMenu_Seats
    {
        static void Prefix(CrewModule __instance)
        {
            try
            {
                int seatCount = __instance.seats?.Length ?? 0;
                int occupied = __instance.seats?.Count(s => s.HasAstronaut) ?? 0;
            }
            catch (Exception e)
            {
                ModLogger.ErrorOnce("AstronautModMain.cs line 2211", e);
            }
        }
    }

    [HarmonyPatch(typeof(CrewModule), "OnSeatChange")]
    public class Patch_CrewModule_OnSeatChange
    {
        static bool Prefix(CrewModule __instance)
        {
            try
            {
                var tr = Traverse.Create(__instance);

                SFS.Parts.Part part = tr.Field("part").GetValue<SFS.Parts.Part>();

                bool anyHasAstronaut = false;
                if (__instance.seats != null)
                {
                    foreach (var seat in __instance.seats)
                    {
                        if (seat.HasAstronaut) { anyHasAstronaut = true; break; }
                    }
                }

                bool hasControl = AstronautModMain.allowUncrewedControl || anyHasAstronaut;
                // Injected CrewModule.hasControl is a local Bool_Reference. Rocket
                // actually listens to the ControlModules on this part.
                if (part != null && AstronautModMain.injectedPartIds.Contains(part.GetInstanceID()))
                    foreach (ControlModule control in part.GetModules<ControlModule>())
                        if (control != null && control.hasControl != null) control.hasControl.Value = hasControl;

                var hasControlRef = tr.Field("hasControl")
                    .GetValue<SFS.Variables.Bool_Reference>();
                if (hasControlRef != null)
                    hasControlRef.Value = hasControl;

                var hatch = tr.Field("hatch").GetValue<GameObject>();
                if (hatch != null)
                    hatch.SetActive(hasControl);

                var interior = tr.Field("interior").GetValue<GameObject>();
                if (interior != null && !interior.activeSelf)
                {
                    interior.SetActive(true);
                }

                float baseMass = tr.Field("baseMass").GetValue<float>();
                float seatMass = 0f;
                if (__instance.seats != null)
                {
                    foreach (var seat in __instance.seats)
                    {
                        if (seat.HasAstronaut) seatMass += 0.2f;
                    }
                }
                if (part != null && part.mass != null)
                    part.mass.Value = baseMass + seatMass;

                return false; // 完全跳过原 OnSeatChange
            }
            catch (Exception e)
            {

                ModLogger.ErrorOnce("Updating crew control", e);
                return true; // 出错时回退到原方法
            }
        }
    }

    [HarmonyPatch(typeof(RocketManager), "SpawnBlueprint")]
    public class Patch_RocketManager_SpawnBlueprint_EnsurePlayer
    {
        static void Postfix()
        {
            try
            {
                Rocket[] rockets = UnityEngine.Object.FindObjectsOfType<Rocket>();
                if (rockets == null || rockets.Length == 0) return;

                List<Rocket> alive = new List<Rocket>();
                foreach (Rocket rocket in rockets)
                {
                    if (rocket == null || rocket.gameObject == null) continue;
                    alive.Add(rocket);
                }
                if (alive.Count == 0) return;

                // 让每个火箭的控制权符合模组规则（有人或允许无人控制）
                foreach (Rocket rocket in alive)
                    RefreshRocketControl(rocket);

                if (PlayerController.main == null) return;

                object current = GetMemberValue(PlayerController.main, "player");
                object currentTarget = current != null ? GetMemberValue(current, "Value") : null;
                if (currentTarget == null || currentTarget is UnityEngine.Object uo && uo == null)
                {
                    Rocket target = null;
                    foreach (Rocket rocket in alive)
                    {
                        if (ReflectionBool.Get(rocket, "hasControl"))
                        {
                            target = rocket;
                            break;
                        }
                    }
                    if (target == null) target = alive[0];

                    SetMemberValue(current, "Value", target);
                    FixMapViewTarget(target);
                }
            }
            catch (Exception e)
            {
                ModLogger.ErrorOnce("Spawn blueprint recovery", e);
            }
        }

        // 起飞/回退后乘员可能尚未完全恢复；这里保证控制权规则仍然生效
        static void RefreshRocketControl(Rocket rocket)
        {
            try
            {
                if (rocket.partHolder == null) return;
                ControlModule[] controls = rocket.partHolder.GetModules<ControlModule>();
                if (controls == null || controls.Length == 0) return;

                CrewModule[] crews = rocket.partHolder.GetModules<CrewModule>() ?? new CrewModule[0];

                // 没有乘员舱的火箭（例如只有探测器核心）完全不受本模组影响：
                // 控制权交由 SFS 原生逻辑（探测器核心的 ControlModule 默认自带控制权）。
                if (crews.Length == 0) return;

                foreach (ControlModule control in controls)
                {
                    if (control == null || control.hasControl == null) continue;

                    Part part = control.GetComponentInParent<Part>();
                    if (part == null) continue;

                    // 仅当该部件自身带 CrewModule 时，才按宇航员占用规则管理控制权；
                    // 纯控制部件（探测器等）保持原生控制权不变。
                    if (!part.HasModule<CrewModule>()) continue;

                    int partOccupied = 0;
                    CrewModule crew = part.GetModules<CrewModule>().FirstOrDefault();
                    if (crew?.seats != null)
                        foreach (CrewModule.Seat seat in crew.seats)
                            if (seat != null && seat.HasAstronaut) partOccupied++;

                    bool partShouldControl = partOccupied > 0 || AstronautModMain.allowUncrewedControl;
                    control.hasControl.Value = partShouldControl;
                }
            }
            catch (Exception e)
            {
                ModLogger.ErrorOnce("Rocket control refresh", e);
            }
        }

        static void FixMapViewTarget(Rocket target)
        {
            try
            {
                if (target == null) return;
                Type mapType = AccessTools.TypeByName("SFS.World.Maps.Map");
                if (mapType == null) return;
                object map = GetMemberValue(null, mapType, "view");
                if (map == null) return;
                object view = GetMemberValue(map, "view");
                if (view == null) return;
                object targetRef = GetMemberValue(view, "target");
                SetMemberValue(targetRef, "Value", target);
            }
            catch (Exception e)
            {
                ModLogger.ErrorOnce("Map view recovery", e);
            }
        }

        static object GetMemberValue(object instance, string name)
        {
            return instance == null ? null : GetMemberValue(instance, instance.GetType(), name);
        }

        static object GetMemberValue(object instance, Type type, string name)
        {
            if (type == null) return null;
            for (Type current = type; current != null; current = current.BaseType)
            {
                FieldInfo field = current.GetField(name,
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null) return field.GetValue(field.IsStatic ? null : instance);
                PropertyInfo property = current.GetProperty(name,
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (property != null) return property.GetValue(property.GetAccessors(true)[0].IsStatic ? null : instance, null);
            }
            return null;
        }

        static void SetMemberValue(object instance, string name, object value)
        {
            if (instance == null) return;
            for (Type type = instance.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(name,
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null)
                {
                    field.SetValue(field.IsStatic ? null : instance, value);
                    return;
                }
                PropertyInfo property = type.GetProperty(name,
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                if (property != null)
                {
                    property.SetValue(instance, value, null);
                    return;
                }
            }
        }
    }

    // 读取形如 Bool_Reference 的对象所代表的布尔值。
    internal static class ReflectionBool
    {
        public static bool Get(object instance, string fieldName)
        {
            try
            {
                object holder = Traverse.Create(instance).Field(fieldName).GetValue();
                if (holder == null) return false;
                if (holder is bool flag) return flag;
                object inner = Traverse.Create(holder).Property("Value").GetValue();
                return inner is bool value && value;
            }
            catch (Exception e)
            {
                ModLogger.ErrorOnce("ReflectionBool:" + fieldName, e);
                return false;
            }
        }
    }

    public static class SeatMenuFallback
    {
        public static void Show(CrewModule crewModule, bool canBoardWorld)
        {
            try
            {
                List<MenuElement> elements = new List<MenuElement>();
                SizeSyncerBuilder.Carrier carrier;
                elements.Add(new SizeSyncerBuilder(out carrier).HorizontalMode(SizeMode.MaxChildSize));

                CrewModule.Seat[] seats = crewModule.seats;
                if (seats == null || seats.Length == 0)
                {
                    elements.Add(TextBuilder.CreateText(() => "No seats"));
                }

                foreach (CrewModule.Seat seat in seats)
                {
                    CrewModule.Seat capturedSeat = seat;
                    bool hasAstro = capturedSeat.HasAstronaut;
                    string astroName = hasAstro ? capturedSeat.astronaut.Value : "";
                    bool enabled = hasAstro || canBoardWorld;

                    if (!enabled)
                    {
                        elements.Add(TextBuilder.CreateText(() => "(Empty seat)"));
                        continue;
                    }

                    string displayText = hasAstro
                        ? ("EVA Exit — " + astroName)
                        : "EVA Board";
                    CrewModule capturedModule = crewModule;
                    bool capturedHasAstro = hasAstro;

                    elements.Add(ButtonBuilder.CreateButton(carrier,
                        () => displayText,
                        () =>
                        {
                            try
                            {
                                if (capturedHasAstro)
                                {
                                    Traverse.Create(capturedModule).Method("EVA_Exit", capturedSeat).GetValue();
                                }
                                else
                                {
                                    Traverse.Create(capturedModule).Method("EVA_Board", capturedSeat).GetValue();
                                }
                            }
                            catch (Exception e)
            {
                ModLogger.ErrorOnce("AstronautModMain.cs line 2329", e);
            }
                        },
                        CloseMode.Current));
                }

                elements.Add(ElementGenerator.VerticalSpace(20));
                elements.Add(ButtonBuilder.CreateButton(carrier,
                    () => "Close",
                    () => { },
                    CloseMode.Current));

                MenuGenerator.OpenMenu(CancelButton.Close, CloseMode.Current, elements.ToArray());
            }
            catch (Exception e)
            {
                ModLogger.ErrorOnce("AstronautModMain.cs line 2345", e);
            }
        }
    }
}
