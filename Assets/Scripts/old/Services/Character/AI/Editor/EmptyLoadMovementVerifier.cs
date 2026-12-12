#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using VContainer;

internal static class EmptyLoadMovementVerifier
{
    internal static JObject VerifyActual(IObjectResolver services, CharacterActor[] actors)
    {
        if (actors.Length != 300) throw new InvalidOperationException("Movement comparison requires the actual300cohort.");
        var equipment = services.Resolve<ICombatEquipmentBurdenQuery>();
        var rows = new JArray();
        foreach (CharacterActor actor in actors)
        {
            float speed = actor.GetMoveSpeed();
            if (float.IsNaN(speed) || float.IsInfinity(speed) || speed < 0f)
                throw new InvalidOperationException("Actual movement speed is invalid.");
            rows.Add(JObject.FromObject(new { characterId = actor.Identity.PersistentId,
                equippedWeight = equipment.GetEquippedWeight(actor.Identity.PersistentId),
                carriedWeight = actor.CarryInventory.GetCurrentWeight(), speed }));
        }
        string baselinePath = Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_EMPTY_LOAD_BASELINE");
        int compared = 0;
        if (!string.IsNullOrEmpty(baselinePath))
        {
            string root = Path.GetFullPath("Artifacts/QA") + Path.DirectorySeparatorChar;
            if (!Path.IsPathRooted(baselinePath)
                || !Path.GetFullPath(baselinePath).StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Movement baseline must be an existing absolute QA artifact path.");
            var before = JObject.Parse(File.ReadAllText(baselinePath));
            var byId = before["rows"].ToDictionary(value => (string)value["characterId"], StringComparer.Ordinal);
            if (byId.Count != actors.Length) throw new InvalidOperationException("Baseline cohort count differs.");
            foreach (JObject row in rows)
            {
                string id = (string)row["characterId"];
                if (!byId.TryGetValue(id, out JToken prior)
                    || (float)prior["equippedWeight"] != (float)row["equippedWeight"]
                    || (float)prior["carriedWeight"] != (float)row["carriedWeight"]
                    || Math.Abs((float)prior["speed"] - (float)row["speed"]) > 0.000001f)
                    throw new InvalidOperationException($"Actual movement differs from baseline: current={row}; before={prior}");
                compared++;
            }
        }
        // Rows above warm the same frozen actual cohort. No simulation yield or
        // changes occur inside these five batches; each batch reads all300actors.
        var milliseconds = new List<double>();
        double checksum = 0d;
        for (int batch = 0; batch < 5; batch++)
        {
            var timer = Stopwatch.StartNew();
            foreach (CharacterActor actor in actors) checksum += actor.GetMoveSpeed();
            timer.Stop();
            milliseconds.Add(timer.Elapsed.TotalMilliseconds);
        }
        double median = milliseconds.OrderBy(value => value).ElementAt(milliseconds.Count / 2);
        string boundaries = PhysicalItemDebugScenarios.VerifyMovementForEditor();
        return JObject.FromObject(new { passed = true, population = actors.Length, compared,
            baselinePath, rows, milliseconds, medianMilliseconds = median, checksum,
            boundaries,
            scope = "Actual frozen canonical300cohort movement query; before/after values and five warm300query batches. Existing loaded/overloaded/zero-capacity/empty/invalid-authority checks run separately. No allocation or rendered FPS claim." });
    }
}
#endif
