using System.Collections;
using System.Reflection;
using System.Runtime.Loader;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Usage: CompatibilityCheck <mod.dll> <Managed folder> <test temp folder>
if (args.Length != 3) throw new ArgumentException("Expected mod.dll, Managed folder and temp folder");
string modPath = Path.GetFullPath(args[0]), managed = Path.GetFullPath(args[1]);
var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(managed);
resolver.AddSearchDirectory(Path.GetDirectoryName(modPath));
using var mod = AssemblyDefinition.ReadAssembly(modPath, new ReaderParameters { AssemblyResolver = resolver });
using var game = resolver.Resolve(new AssemblyNameReference("Assembly-CSharp", new Version(0, 0, 0, 0)));
var failures = new List<string>();
int members = 0, patches = 0;
IEnumerable<TypeDefinition> Types(IEnumerable<TypeDefinition> types) =>
    types.SelectMany(t => new[] { t }.Concat(Types(t.NestedTypes)));
var types = Types(mod.MainModule.Types).ToArray();
bool External(TypeReference type)
{
    string scope = type.GetElementType().Scope?.Name ?? "";
    return scope.StartsWith("Unity") || scope.StartsWith("Assembly-CSharp") ||
        scope is "0Harmony" or "Newtonsoft.Json";
}
foreach (var method in types.SelectMany(t => t.Methods).Where(m => m.HasBody))
foreach (var instruction in method.Body.Instructions)
{
    try
    {
        if (instruction.Operand is MethodReference call && External(call.DeclaringType))
        {
            members++;
            if (call.Resolve() == null) failures.Add("Missing method: " + call.FullName);
        }
        else if (instruction.Operand is FieldReference field && External(field.DeclaringType))
        {
            members++;
            if (field.Resolve() == null) failures.Add("Missing field: " + field.FullName);
        }
    }
    catch (Exception e) { failures.Add(method.FullName + ": " + e.Message); }
}
foreach (var type in types)
foreach (var attr in type.CustomAttributes.Where(a => a.AttributeType.FullName == "HarmonyLib.HarmonyPatch"))
{
    if (attr.ConstructorArguments.Count < 2) { failures.Add("Unvalidated patch " + type.FullName); continue; }
    var targetType = ((TypeReference)attr.ConstructorArguments[0].Value).Resolve();
    string name = (string)attr.ConstructorArguments[1].Value;
    var candidates = targetType.Methods.Where(m => m.Name == name).ToArray();
    if (attr.ConstructorArguments.Count == 3)
    {
        var parameters = ((CustomAttributeArgument[])attr.ConstructorArguments[2].Value)
            .Select(a => ((TypeReference)a.Value).FullName);
        candidates = candidates.Where(m => m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(parameters)).ToArray();
    }
    if (candidates.Length != 1) { failures.Add($"{type.Name}: target count {candidates.Length}"); continue; }
    var target = candidates[0];
    patches++;
    foreach (var patch in type.Methods.Where(m => m.Name is "Prefix" or "Postfix" or "Finalizer"))
    foreach (var p in patch.Parameters)
    {
        string expected = null;
        if (p.Name == "__instance") expected = targetType.FullName;
        else if (p.Name == "__result") expected = target.ReturnType.FullName;
        else if (p.Name.StartsWith("___"))
        {
            expected = targetType.Fields.FirstOrDefault(f => f.Name == p.Name[3..])?.FieldType.FullName;
            if (expected == null) failures.Add(type.Name + " missing field " + p.Name);
        }
        else if (!p.Name.StartsWith("__"))
        {
            expected = target.Parameters.FirstOrDefault(a => a.Name == p.Name)?.ParameterType.FullName;
            if (expected == null) failures.Add(type.Name + " missing argument " + p.Name);
        }
        string actual = p.ParameterType.FullName.TrimEnd('&');
        if (expected != null && actual != expected.TrimEnd('&') && actual != "System.Object")
            failures.Add($"{type.Name}.{p.Name}: {actual} != {expected}");
    }
}
var worldSave = game.MainModule.GetType("SFS.World.WorldSave");
var saveBody = worldSave.Methods.Single(m => m.Name == "Save").Body.Instructions;
foreach (string name in new[] { "get_DisableAstronauts", "Save_AstronautStates" })
    if (saveBody.Count(i => i.Operand is MethodReference m && m.Name == name) != 1)
        failures.Add("Roster transpiler pattern changed: " + name);
if (mod.MainModule.AssemblyReferences.Any(a => a.Name is "UITools" or "CustomSaveData"))
    failures.Add("Optional dependency is a hard reference");
Console.WriteLine($"Metadata: {members} member references, {patches} Harmony targets/signatures");
if (failures.Count > 0)
{
    foreach (string error in failures.Distinct()) Console.Error.WriteLine(error);
    return 1;
}

// Execute managed data logic only. Unity components and native engine methods
// are deliberately not constructed or invoked by this test runner.
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    string path = Path.Combine(managed, name.Name + ".dll");
    return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
};
var runtime = AssemblyLoadContext.Default.LoadFromAssemblyPath(modPath);
var runtimeGame = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(managed, "Assembly-CSharp.dll"));
object Invoke(string type, string name, params object[] values) => runtime.GetType("AstronautMod." + type, true)
    .GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, values);
object Make(string nested, params object[] values) => Activator.CreateInstance(runtimeGame.GetType(nested, true), values);
object Get(object obj, string field) => obj.GetType().GetField(field).GetValue(obj);
void Set(object obj, string field, object value) => obj.GetType().GetField(field).SetValue(obj, value);
int cases = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new Exception("FAIL: " + message);
    cases++;
}
string rosterType = "SFS.World.WorldSave+Astronauts";
object roster = Make(rosterType);
var astronauts = (IList)Get(roster, "astronauts");
astronauts.Add(Make(rosterType + "+Data", "Alive", true));
astronauts.Add(Make(rosterType + "+Data", "Dead", false));
astronauts.Add(Make(rosterType + "+Data", "Alive", true));
astronauts.Add(null);
object eva = Make(rosterType + "+EVA");
object location = Make("SFS.World.WorldSave+LocationData");
Set(location, "address", "Earth");
Set(eva, "location", location);
Set(eva, "astronautName", "Alive");
Set(eva, "fuelPercent", 0.25d);
((IList)Get(roster, "eva")).Add(eva);
((IList)Get(roster, "crew_World")).Add(Make(rosterType + "+Crew_World", "Alive"));
Set(roster, "flags", null);
Set(roster, "collectedRocks", null);
Invoke("RosterPersistence", "Normalize", roster);
Check(astronauts.Count == 2, "null/duplicate roster entries removed");
Check(!(bool)Get(astronauts[1], "alive"), "saved death is authoritative");
Check(((IList)Get(roster, "crew_World")).Count == 0, "EVA takes priority over stale crew list");
Check((double)Get(eva, "fuelPercent") == .25d, "normalization preserves EVA fuel");
Check(Get(roster, "flags") != null && Get(roster, "collectedRocks") != null, "missing collections repaired");
Check(Invoke("RosterPersistence", "Normalize", new object[] { null }) != null, "missing roster repaired");
var seatType = "SFS.World.CrewModule+Seat";
object oldSeat = Make(seatType), restoredSeat = Make(seatType);
Invoke("CrewLifecycle", "Register", "Same", oldSeat);
Check(!(bool)Invoke("CrewLifecycle", "CanAssign", "Same", restoredSeat), "duplicate seat assignment rejected");
Invoke("CrewLifecycle", "Register", "Same", restoredSeat);
Check(!(bool)Invoke("CrewLifecycle", "Forget", "Same", oldSeat), "deferred destruction cannot release restored seat");
Check((bool)Invoke("CrewLifecycle", "Owns", "Same", restoredSeat), "restored seat still owns astronaut");
Check((bool)Invoke("CrewLifecycle", "Forget", "Same", restoredSeat), "owner can release its own seat");
Check((bool)Invoke("Patch_PartIconCreator_Render_FuelPipeSize", "IsPipeName", "Fuel Pipe Corner"), "pipe icon matched");
Check(!(bool)Invoke("Patch_PartIconCreator_Render_FuelPipeSize", "IsPipeName", "Upper Stage Fuel Tank"), "tank icon excluded");
Check((string)Invoke("Patch_FlightInfoDrawer_HideForEVA", "ValueAfterColon", "质量： 12t") == "12t", "full-width colon translation");
Check((string)Invoke("Patch_FlightInfoDrawer_HideForEVA", "ValueAfterColon", "12t") == "12t", "colon-free translation");
string temp = Path.Combine(Path.GetFullPath(args[2]), Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(temp);
try
{
    string path = Path.Combine(temp, "Astronauts.txt");
    Parallel.For(1, 41, i => Invoke("RosterPersistence", "Commit", path, i.ToString(), (long)i));
    Check(File.ReadAllText(path) == "40", "out-of-order workers cannot overwrite newer roster");
    string quick = Path.Combine(temp, "Quick", "Astronauts.txt");
    Invoke("RosterPersistence", "Commit", quick, "quicksave", 1L);
    Check(File.ReadAllText(quick) == "quicksave" && File.ReadAllText(path) == "40", "quicksave has independent revision/path");
    using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
    {
        try { Invoke("RosterPersistence", "Commit", path, "blocked", 41L); }
        catch (TargetInvocationException e) when (e.InnerException is IOException) { }
    }
    Check(File.ReadAllText(path) == "40", "failed replacement preserves original file");
    Check(Directory.GetFiles(temp, "*.tmp", SearchOption.AllDirectories).Length == 0, "temporary files cleaned on failure");
}
finally { Directory.Delete(temp, true); }
Console.WriteLine($"PASS: {cases} managed regression assertions. Engine play-testing still required.");
return 0;
