using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using DungeonStory.Tests.WorldContracts;
using NUnit.Framework;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyDiningCultureContracts()
        {
            RequireBatch();
            var checks=new List<string>();
            // Fixed public test fixtures only; no private game-state access or assembly-wide type scan.
            foreach (var type in new[] {typeof(CharacterMoodOwnerContractTests),typeof(CustomerExperienceContractTests),typeof(CaptiveMealContractTests),typeof(CustomsContractTests)})
            {
                foreach (var method in type.GetMethods(BindingFlags.Public|BindingFlags.Instance|BindingFlags.DeclaredOnly))
                {
                    var cases=method.GetCustomAttributes<TestCaseAttribute>();
                    bool parameterized=false;
                    foreach (var testCase in cases) { parameterized=true; Run(type,method,testCase.Arguments); }
                    if (!parameterized && method.IsDefined(typeof(TestAttribute),true)) Run(type,method,Array.Empty<object>());
                }
            }
            void Run(Type type,MethodInfo method,object[] arguments)
            {
                object fixture=Activator.CreateInstance(type);
                string name=type.Name+"."+method.Name+"("+string.Join(",",arguments)+")";
                try { method.Invoke(fixture,arguments); checks.Add("PASS "+name); }
                catch(Exception error) { checks.Add("FAIL "+name+" "+(error.InnerException??error)); }
                finally { (fixture as IDisposable)?.Dispose(); }
            }
            File.WriteAllLines(EvidencePath("dining-culture-contracts.txt"),checks);
            foreach(var check in checks) if(check.StartsWith("FAIL ",StringComparison.Ordinal)) throw new InvalidOperationException(check);
            DiningCultureAssetSetup.Ensure();
        }
    }
}
