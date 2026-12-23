using System;
using System.Collections.Generic;
using HarmonyLib;
using SFS.Builds;
using SFS.Career;
using SFS.Parts;
using SFS.World;
using SFS.World.Maps;
using SFS.WorldBase;

namespace AstronautMod
{
    // Seats are plain C# objects. Unity may run their OnDestroy at the end of
    // the frame, after a different seat with the same occupant has been loaded.
    internal static class CrewLifecycle
    {
        private static readonly Dictionary<string, CrewModule.Seat> owners = new Dictionary<string, CrewModule.Seat>();
        private static readonly HashSet<string> pendingEva = new HashSet<string>();

        internal static void Reset()
        {
            owners.Clear();
            pendingEva.Clear();
            NativeAstronautUI.ResetMission();
            Patch_EndMission.Confirmed = null;
            if (AstronautState.main != null) AstronautState.main.crew_Build?.Clear();
        }

        internal static void BeginLoad(WorldSave save)
        {
            Reset();
            if (save == null) return;
            save.astronauts = RosterPersistence.Normalize(save.astronauts);
            foreach (var eva in save.astronauts.eva) pendingEva.Add(eva.astronautName);
        }

        internal static void EndLoad() => pendingEva.Clear();

        internal static bool CanAssign(string name, CrewModule.Seat seat)
        {
            if (string.IsNullOrEmpty(name) || pendingEva.Contains(name)) return false;
            return !owners.TryGetValue(name, out var current) || ReferenceEquals(seat, current);
        }

        internal static bool Owns(string name, CrewModule.Seat seat) =>
            owners.TryGetValue(name, out var current) && ReferenceEquals(current, seat);

        internal static void Register(string name, CrewModule.Seat seat)
        {
            if (!string.IsNullOrEmpty(name)) owners[name] = seat;
        }

        internal static bool Forget(string name, CrewModule.Seat seat)
        {
            return !string.IsNullOrEmpty(name) && owners.TryGetValue(name, out var current) &&
                   ReferenceEquals(current, seat) && owners.Remove(name);
        }

        internal static void Release(CrewModule.Seat seat, bool fatal)
        {
            string name = seat?.astronaut?.Value;
            if (!Forget(name, seat) || AstronautState.main == null) return;
            AstronautState.main.RemoveCrew(name);
            if (!fatal) return;
            var data = AstronautState.main.GetAstronautByName(name);
            if (data == null) return;
            data.alive = false;
            CrewDiagnostics.Event("crash-killed", name, "crew compartment destroyed");
        }

        internal static void KillCrew(CrewModule[] modules)
        {
            foreach (var crew in modules)
            {
                if (crew == null || crew.seats == null) continue;
                foreach (var seat in crew.seats) Release(seat, fatal: true);
            }
        }
    }

    [HarmonyPatch(typeof(GameManager), "LoadSave")]
    internal static class WorldRebuild
    {
        internal static bool Active { get; private set; }

        static void Prefix(WorldSave save)
        {
            Active = true;
            CrewLifecycle.BeginLoad(save);
        }

        static void Postfix()
        {
            AstronautModMain.EnsureAllStateLists();
            CustomSaveBridge.RecoverAfterWorldLoad();
        }

        // LoadSave also runs without SpawnBlueprint, e.g. when loading a quicksave.
        static void Finalizer()
        {
            CrewLifecycle.EndLoad();
            Active = false;
        }
    }

    [HarmonyPatch(typeof(SavingCache), "OnWorldExit")]
    internal static class Patch_WorldExit
    {
        static void Postfix()
        {
            CrewLifecycle.Reset();
            CustomSaveBridge.ClearWorldSnapshot();
            if (AstronautState.main != null) AstronautState.main.state = new WorldSave.Astronauts();
        }
    }

    [HarmonyPatch(typeof(BuildState), "Clear")]
    internal static class Patch_BuildClear
    {
        // SFS calls Exit on the active and inactive grids itself. Do not clear
        // variables on unrelated parts, pick-grid previews or other loaded scenes.
        static void Postfix() => CrewLifecycle.Reset();
    }

    [HarmonyPatch(typeof(CrewModule.Seat), "OnStart")]
    internal static class Patch_Seat_OnStart
    {
        static bool Prefix(CrewModule.Seat __instance)
        {
            string name = __instance.astronaut?.Value;
            if (string.IsNullOrEmpty(name) || AstronautState.main == null || AstronautState.main.state == null)
                return false;
            AstronautModMain.EnsureAllStateLists();
            if (CrewLifecycle.Owns(name, __instance)) return false;
            if (!CrewLifecycle.CanAssign(name, __instance) ||
                AstronautState.main.GetAstronautByName(name)?.alive != true ||
                NativeAstronautUI.SafeGetAstronautState(name) != AstronautState.State.Available)
            {
                __instance.astronaut.Value = "";
                if (__instance.externalSeat && __instance.resources != null)
                    __instance.resources.fuelPercent.Value = -1.0;
                if (__instance.astronautModel != null) __instance.astronautModel.SetActive(false);
                return false;
            }
            // Native OnStart registers the occupant and shows the external model.
            return true;
        }

        static void Postfix(CrewModule.Seat __instance)
        {
            if (AstronautState.main != null && AstronautState.main.state != null)
                CrewLifecycle.Register(__instance.astronaut?.Value, __instance);
        }
    }

    [HarmonyPatch(typeof(CrewModule.Seat), "Exit")]
    internal static class Patch_SeatExit
    {
        static void Prefix(CrewModule.Seat __instance, out string __state) => __state = __instance.astronaut?.Value;
        static void Postfix(CrewModule.Seat __instance, string __state)
        {
            if (string.IsNullOrEmpty(__instance.astronaut?.Value)) CrewLifecycle.Forget(__state, __instance);
        }
    }

    [HarmonyPatch(typeof(CrewModule.Seat), "OnDestroy")]
    internal static class Patch_Seat_OnDestroy
    {
        static bool Prefix(CrewModule.Seat __instance)
        {
            if (!WorldRebuild.Active) CrewLifecycle.Release(__instance, fatal: false);
            return false;
        }
    }

    [HarmonyPatch(typeof(CrewModule), "OnDestroy")]
    internal static class Patch_CrewModuleDestroyed
    {
        static void Prefix(CrewModule __instance)
        {
            var part = __instance.GetComponent<Part>();
            if (part != null) AstronautModMain.injectedPartIds.Remove(part.GetInstanceID());
            __instance.seats ??= Array.Empty<CrewModule.Seat>();
        }
    }

    [HarmonyPatch(typeof(Part), "DestroyPart")]
    internal static class Patch_CrewPartDestroyed
    {
        // A capsule may be lost while the rest of the rocket survives.
        static void Prefix(Part __instance, DestructionReason reason)
        {
            if (reason != DestructionReason.Intentional && !WorldRebuild.Active && GameManager.main != null)
                CrewLifecycle.KillCrew(__instance.GetComponentsInChildren<CrewModule>(true));
        }
    }

    [HarmonyPatch(typeof(RocketManager), "DestroyRocket")]
    internal static class Patch_CrewRocketDestroyed
    {
        static void Prefix(Rocket rocket, DestructionReason reason)
        {
            if (WorldRebuild.Active || rocket == null) return;
            bool confirmed = ReferenceEquals(rocket, Patch_EndMission.Confirmed);
            if (confirmed) Patch_EndMission.Confirmed = null;
            if (confirmed || reason != DestructionReason.Intentional)
                CrewLifecycle.KillCrew(rocket.GetComponentsInChildren<CrewModule>(true));
        }
    }

    [HarmonyPatch(typeof(EndMissionMenu), "OpenEndMissionMenu")]
    internal static class Patch_CrewRecovery
    {
        internal static Rocket Recoverable { get; private set; }

        static void Prefix(Player target)
        {
            Recoverable = target is Rocket rocket && rocket != null && MapRocket.CanRecover(rocket, false)
                ? rocket : null;
        }

        static void Finalizer() => Recoverable = null;
    }

    [HarmonyPatch(typeof(CrewModule), "get_HasCrew")]
    internal static class Patch_CrewModule_HasCrew
    {
        // SFS otherwise routes even recoverable capsules into its destructive
        // confirmation. Preserve the actual value for every other caller.
        static void Postfix(CrewModule __instance, ref bool __result)
        {
            if (Patch_CrewRecovery.Recoverable != null && __instance.Rocket == Patch_CrewRecovery.Recoverable)
                __result = false;
        }
    }

    [HarmonyPatch(typeof(EndMissionMenu), "Complete")]
    internal static class Patch_EndMission
    {
        // The native confirmation precedes Complete. Its callback can run later.
        internal static Rocket Confirmed;
        static void Prefix(Player ___recoveryTarget, bool ___recovered) =>
            Confirmed = ___recovered ? null : ___recoveryTarget as Rocket;
    }
}
