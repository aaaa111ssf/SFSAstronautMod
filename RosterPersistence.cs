using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using SFS;
using SFS.Career;
using SFS.Parsers.Json;
using SFS.UI;
using SFS.World;
using SFS.WorldBase;
using Roster = SFS.World.WorldSave.Astronauts;

namespace AstronautMod
{
    internal static class RosterPersistence
    {
        // SavingCache copies a roster on the main thread, then starts an independent
        // writer. The order in which those threads reach WorldSave.Save is arbitrary.
        private sealed class Revision
        {
            internal readonly long Number = Interlocked.Increment(ref nextRevision);
        }

        private static long nextRevision;
        private static readonly ConditionalWeakTable<Roster, Revision> revisions = new ConditionalWeakTable<Roster, Revision>();
        private static readonly Dictionary<string, long> committed = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        internal static void Stamp(Roster data) => revisions.GetValue(data, _ => new Revision());

        // Both versions call GetCopy before GameManager.LoadSave. Normalize at the
        // file boundary too, so a partial roster cannot abort preload on a worker.
        internal static Roster Normalize(Roster data)
        {
            data ??= new Roster();
            data.astronauts ??= new List<Roster.Data>();
            data.crew_World ??= new List<Roster.Crew_World>();
            data.eva ??= new List<Roster.EVA>();
            data.flags ??= new List<Roster.Flag>();
            data.collectedRocks ??= new Dictionary<string, HashSet<long>>();
            var known = new HashSet<string>(StringComparer.Ordinal);
            data.astronauts.RemoveAll(a => string.IsNullOrWhiteSpace(a?.astronautName) || !known.Add(a.astronautName));
            var alive = new HashSet<string>(data.astronauts.Where(a => a.alive).Select(a => a.astronautName));
            var assigned = new HashSet<string>(StringComparer.Ordinal);
            // A saved EVA is spawned after the rockets. Give it priority over any stale seat.
            data.eva.RemoveAll(e => e == null || string.IsNullOrWhiteSpace(e.location?.address) ||
                !alive.Contains(e.astronautName) || !assigned.Add(e.astronautName));
            data.crew_World.RemoveAll(c => c == null || !alive.Contains(c.astronautName) || !assigned.Add(c.astronautName));
            data.flags.RemoveAll(f => string.IsNullOrWhiteSpace(f?.location?.address));
            foreach (string planet in data.collectedRocks.Where(p => p.Value == null).Select(p => p.Key).ToArray())
                data.collectedRocks[planet] = new HashSet<long>();
            return data;
        }

        internal static void SaveEdit()
        {
            try
            {
                if (AstronautState.main == null || Base.worldBase == null || SavingCache.main == null) return;
                IFolder path = Base.worldBase.paths?.worldPersistentPath;
                if (path == null) return;
                AstronautModMain.EnsureAllStateLists();
                Roster live = GameManager.main != null ? AstronautState.main.GetAstronautSave_Game() : AstronautState.main.state;
                Roster snapshot = SavingCache.GetCopy(live);
                SavingCache.main.UpdateWorldPersistent(save => save.astronauts = snapshot);
                // Creating only Astronauts.txt in a new world makes the next full
                // preload fail its Rockets.txt check (1.6 discards the whole save).
                if (!path.GetFile("Rockets.txt").Exists())
                {
                    WorldSave save = SavingCache.main.LoadWorldPersistent(MsgDrawer.main, false, false);
                    save.astronauts = snapshot;
                    SavingCache.main.UpdateWorldPersistent(cached => cached.astronauts = snapshot);
                    WorldSave.Save(path, false, save, Base.worldBase.IsCareer);
                    return;
                }
                Write(path, snapshot);
            }
            catch (Exception error)
            {
                ModLogger.ErrorOnce("Saving astronaut changes", error);
            }
        }

        // Called from WorldSave.Save on a worker: never look up the active world or
        // update its cache here. A quicksave and a launch revert have their own paths.
        internal static void Write(IFolder path, Roster snapshot)
        {
            if (path == null || snapshot == null) return;
            try
            {
                long revision = revisions.GetValue(snapshot, _ => new Revision()).Number;
                IFile file = path.GetFile("Astronauts.txt");
                string json = JsonWrapper.ToJson(snapshot, pretty: false);
                if (file is DefaultFile) Commit(file.Path, json, revision);
                else lock (committed) file.WriteText(json);
            }
            catch (Exception error)
            {
                ModLogger.ErrorOnce("Writing Astronauts.txt: " + path.Path, error);
            }
        }

        internal static bool Commit(string file, string json, long revision)
        {
            string target = Path.GetFullPath(file);
            lock (committed)
            {
                if (committed.TryGetValue(target, out long last) && last > revision) return false;
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temp, json);
                    if (File.Exists(target)) File.Replace(temp, target, null);
                    else File.Move(temp, target);
                    committed[target] = revision;
                    return true;
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
            }
        }
    }

    [HarmonyPatch(typeof(WorldSave), "TryLoad")]
    internal static class Patch_RosterLoad
    {
        static void Postfix(bool __result, WorldSave worldSave)
        {
            if (__result && worldSave != null)
                worldSave.astronauts = RosterPersistence.Normalize(worldSave.astronauts);
        }
    }

    [HarmonyPatch(typeof(GameManager), "CreateWorldSave")]
    internal static class Patch_CaptureRoster
    {
        static void Postfix(WorldSave __result)
        {
            if (__result != null) __result.astronauts = SavingCache.GetCopy(__result.astronauts);
        }
    }

    [HarmonyPatch(typeof(SavingCache), "GetCopy", new Type[] { typeof(Roster) })]
    internal static class Patch_RosterCopy
    {
        static void Postfix(Roster __result)
        {
            // Native GetCopy shares these lists with the source.
            __result.eva = __result.eva?.ToList() ?? new List<Roster.EVA>();
            __result.flags = __result.flags?.ToList() ?? new List<Roster.Flag>();
            RosterPersistence.Stamp(__result);
        }
    }

    [HarmonyPatch(typeof(WorldSave), "Save")]
    internal static class Patch_RosterWrite
    {
        // Replace the one native write in place. Save_AstronautStates also mutates
        // the current cache even for unrelated files, so it cannot run on this path.
        static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo disabled = AccessTools.PropertyGetter(typeof(DevSettings), "DisableAstronauts");
            MethodInfo save = AccessTools.Method(typeof(WorldSave), "Save_AstronautStates");
            MethodInfo write = AccessTools.Method(typeof(RosterPersistence), nameof(RosterPersistence.Write));
            foreach (var code in instructions)
            {
                if (code.Calls(disabled))
                {
                    code.opcode = OpCodes.Ldc_I4_0;
                    code.operand = null;
                }
                else if (code.Calls(save)) code.operand = write;
                yield return code;
            }
        }
    }
}
