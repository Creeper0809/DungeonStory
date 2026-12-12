#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Newtonsoft.Json.Linq;
using UnityEngine;

internal static class LivingVictimSelectionVerifier
{
    internal static JObject VerifyActual(Grid grid, CharacterActor[] actors)
    {
        Require(actors.Length == 300, "Victim selection comparison requires actual300 residents.");
        int controlledChecks = VerifyControlled(grid);
        var attackers = new[] { actors[0], actors[actors.Length / 2], actors[actors.Length - 1] };
        foreach (CharacterActor attacker in attackers)
            Require(ReferenceEquals(OriginalSelection(attacker, actors),
                CharacterBreakdownActionRunner.FindLivingVictim(attacker, actors)), "Actual warmup selected a different victim.");

        var before = new List<double>();
        var after = new List<double>();
        int matches = 0;
        for (int pair = 0; pair < 9; pair++)
        {
            CharacterActor attacker = attackers[pair % attackers.Length];
            CharacterActor expected = null, actual = null;
            double Run(bool original)
            {
                long start = Stopwatch.GetTimestamp();
                if (original) expected = OriginalSelection(attacker, actors);
                else actual = CharacterBreakdownActionRunner.FindLivingVictim(attacker, actors);
                return (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
            }
            if (pair % 2 == 0) { before.Add(Run(true)); after.Add(Run(false)); }
            else { after.Add(Run(false)); before.Add(Run(true)); }
            Require(actual != null && ReferenceEquals(expected, actual), "Paired actual selection changed its victim.");
            matches++;
        }
        before.Sort(); after.Sort();
        double oldMedian = before[before.Count / 2], newMedian = after[after.Count / 2];
        return JObject.FromObject(new {
            passed = newMedian < oldMedian, population = actors.Length, controlledChecks, pairedMatches = matches,
            beforeMedianMilliseconds = oldMedian, afterMedianMilliseconds = newMedian,
            reductionPercent = 100.0 * (oldMedian - newMedian) / oldMedian,
            scope = "Paused actual300resident inputs; one local original selection kernel; warmup and nine alternating pairs. No whole-frame FPS, allocation or rendered-Player claim. Subsequent operating scenario runs normally."
        });
    }

    private static int VerifyControlled(Grid grid)
    {
        var created = new List<CharacterActor>();
        var definitions = new List<CharacterSO>();
        int checks = 0;
        CharacterActor Create(int x, int y)
        {
            var go = new GameObject("QA victim selection " + created.Count);
            go.AddComponent<SpriteRenderer>();
            CharacterActor actor = go.AddComponent<CharacterActor>();
            created.Add(actor);
            CharacterAiEditorTestDependencies.Inject(go);
            CharacterSO definition = CharacterAiEditorTestDependencies.CreateCharacterFixtureData(
                CharacterType.NPC, go.name, "Orc");
            definitions.Add(definition);
            actor.Initialization(definition);
            actor.Identity.SetPersistentId("character:qa:victim-selection:" + created.Count);
            actor.SetLifecycleState(CharacterLifecycleState.Active);
            actor.transform.position = grid.GetWorldPos(new Vector2Int(x, y));
            Require(actor.GetNowXY() == new Vector2Int(x, y), "Controlled actor grid position was not applied.");
            CharacterAiEditorTestDependencies.BodyHealthRuntime.ConfigureVitals(actor, 100f, resetCurrentHealth: true);
            return actor;
        }
        void Check(CharacterActor attacker, CharacterActor expected, params CharacterActor[] population)
        {
            Require(ReferenceEquals(expected, CharacterBreakdownActionRunner.FindLivingVictim(attacker, population)),
                "Controlled selection priority changed at case " + checks);
            Require(ReferenceEquals(expected, OriginalSelection(attacker, population)), "Controlled expectation did not match the previous rule.");
            checks++;
        }
        try
        {
            CharacterActor attacker = Create(40, 0), near = Create(43, 0), isolated = Create(60, 0);
            CharacterActor neighbour = Create(43, 1), other = Create(42, 0);
            CharacterActor retired = Create(60, 0), expedition = Create(60, 1);
            retired.SetLifecycleState(CharacterLifecycleState.Despawned);
            expedition.SetLifecycleState(CharacterLifecycleState.OnExpedition);
            CharacterActor[] population = { attacker, near, isolated, neighbour, other, retired, expedition };
            Check(attacker, isolated, population);
            CharacterAiEditorTestDependencies.BodyHealthRuntime.ApplyLegacyDamage(near, 70f, "qa:victim-priority", allowDeath: false);
            Check(attacker, near, population);
            CharacterAiEditorTestDependencies.BodyHealthRuntime.ApplyLegacyDamage(isolated, 70f, "qa:victim-neighbour-tie", allowDeath: false);
            Check(attacker, isolated, population);
            near.transform.position = grid.GetWorldPos(new Vector2Int(35, 0));
            isolated.transform.position = grid.GetWorldPos(new Vector2Int(45, 0));
            Check(attacker, near, attacker, near, isolated);
            Check(attacker, isolated, attacker, isolated, near);
            isolated.transform.position = grid.GetWorldPos(new Vector2Int(44, 0));
            Check(attacker, isolated, attacker, near, isolated);
            isolated.transform.position = near.transform.position;
            Check(attacker, near, attacker, near, isolated);
            Check(attacker, null, attacker, null, retired, expedition);
            Check(null, null, population);
            return checks;
        }
        finally
        {
            foreach (CharacterActor actor in created) if (actor != null) UnityEngine.Object.DestroyImmediate(actor.gameObject);
            foreach (CharacterSO definition in definitions) if (definition != null) UnityEngine.Object.DestroyImmediate(definition);
        }
    }

    // Only the previous local selection kernel is retained for paired timing
    // and output comparison; this is not a copy of the runner or its commands.
    private static CharacterActor OriginalSelection(CharacterActor attacker, IReadOnlyList<CharacterActor> actors)
    {
        if (attacker == null) return null;
        bool Eligible(CharacterActor value) => value != null && !value.IsDead
            && value.CurrentLifecycleState != CharacterLifecycleState.Despawned
            && value.CurrentLifecycleState != CharacterLifecycleState.OnExpedition;
        int Distance(Vector2Int left, Vector2Int right) => Mathf.Abs(left.x - right.x) + Mathf.Abs(left.y - right.y);
        CharacterActor best = null;
        float bestHealth = float.PositiveInfinity, bestSentiment = float.PositiveInfinity;
        int bestNearby = int.MaxValue, bestDistance = int.MaxValue;
        Vector2Int origin = attacker.GetNowXY();
        for (int index = 0; index < actors.Count; index++)
        {
            CharacterActor candidate = actors[index];
            if (!Eligible(candidate) || candidate == attacker || candidate.IsDead) continue;
            float health = candidate.CurrentHealth / Mathf.Max(1f, candidate.MaxHealth);
            int nearby = 0;
            Vector2Int candidatePosition = candidate.GetNowXY();
            for (int otherIndex = 0; otherIndex < actors.Count; otherIndex++)
            {
                CharacterActor other = actors[otherIndex];
                if (Eligible(other) && other != candidate && !other.IsDead
                    && Distance(candidatePosition, other.GetNowXY()) <= 3) nearby++;
            }
            float sentiment = attacker.SocialMemory?.GetRelationshipSentiment(candidate) ?? 0f;
            int distance = Distance(origin, candidate.GetNowXY());
            if (best != null && (health > bestHealth || Mathf.Approximately(health, bestHealth)
                && (nearby > bestNearby || nearby == bestNearby && (sentiment > bestSentiment
                    || Mathf.Approximately(sentiment, bestSentiment) && distance >= bestDistance)))) continue;
            best = candidate; bestHealth = health; bestNearby = nearby; bestSentiment = sentiment; bestDistance = distance;
        }
        return best;
    }

    private static void Require(bool condition, string detail)
    { if (!condition) throw new InvalidOperationException(detail); }
}
#endif
