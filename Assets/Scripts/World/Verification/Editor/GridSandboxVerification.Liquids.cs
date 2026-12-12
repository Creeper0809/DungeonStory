using System;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static void VerifyNaturalEnvironmentContracts()
        {
            NaturalTerrainAuthoring.CreateAssets();
            if (!UnityEditor.EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"))
                throw new InvalidOperationException("Content identity publication menu is unavailable.");
            var names = new[] { "LiquidContractTests", "WaterNavigationContractTests", "CustomerWaterNavigationContractTests", "ImmersionBodyContractTests", "TerrainGenerationContractTests",
                "ResourceSiteContractTests", "FacilityNaturalResourceContractTests" };
            var log = new System.Collections.Generic.List<string>();
            var failures = new System.Collections.Generic.List<Exception>();
            try
            {
                foreach (string name in names)
                {
                    var types = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name.StartsWith("DungeonStory.World.", StringComparison.Ordinal) && a.GetName().Name.EndsWith("Tests", StringComparison.Ordinal))
                        .SelectMany(a => a.GetTypes()).Where(t => t.Name == name).ToArray();
                    if (types.Length != 1) throw new InvalidOperationException("Missing or ambiguous public contract fixture: " + name);
                    var type = types[0];
                    foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.Static))
                    {
                        var cases = method.GetCustomAttributes<TestCaseAttribute>().ToArray();
                        if (cases.Length == 0 && method.GetCustomAttribute<TestAttribute>() == null) continue;
                        var arguments = cases.Length == 0 ? new[] { Array.Empty<object>() } : cases.Select(c => c.Arguments).ToArray();
                        foreach (var args in arguments)
                        {
                            object fixture = Activator.CreateInstance(type);
                            string title = name + "." + method.Name + "(" + string.Join(",", args) + ")";
                            try
                            {
                                foreach (var setup in type.GetMethods().Where(m => m.GetCustomAttribute<SetUpAttribute>() != null)) setup.Invoke(fixture, null);
                                method.Invoke(fixture, args); log.Add("PASS " + title);
                            }
                            catch (TargetInvocationException error)
                            {
                                var cause = error.InnerException ?? error;
                                log.Add("FAIL " + title + "\n" + cause);
                                failures.Add(new InvalidOperationException(title, cause));
                            }
                            finally
                            { foreach (var teardown in type.GetMethods().Where(m => m.GetCustomAttribute<TearDownAttribute>() != null)) teardown.Invoke(fixture, null); }
                        }
                    }
                }
                if (failures.Count != 0) throw new AggregateException("Natural environment contract failures", failures);
            }
            finally { File.WriteAllLines(EvidencePath("natural-environment-contracts.txt"), log); }
        }
    }
}
