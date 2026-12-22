using System;
using System.Collections.Generic;
using static DungeonStory.World.Runes.RunePostTriggerEffect;

namespace DungeonStory.World.Runes
{
    public static class CircuitCompiler
    {
        public static CompiledCircuit Compile(RuneCatalog catalog, CircuitPatternInstance pattern,
            IReadOnlyDictionary<int, string> slotRunes, IReadOnlyDictionary<int, string> primaryItemIds = null,
            IReadOnlyDictionary<int, string> secondaryItemIds = null)
        {
            if (catalog == null || pattern == null || slotRunes == null) throw new ArgumentNullException();
            try
            {
                return new Builder(catalog, pattern, slotRunes, primaryItemIds, secondaryItemIds).Compile();
            }
            catch (InvalidOperationException error) { return new CompiledCircuit { ValidationError = error.Message }; }
            catch (OverflowException) { return new CompiledCircuit { ValidationError = "Circuit budget overflow." }; }
        }

        private struct Branch
        {
            internal bool FriendlySafe, Room, Stun, Mix;
            internal int Split, Charges, Absorb, Chain, Bounce, Burst;
            internal double Power, Range, Delay, Cost, Health, Fear, BurstInterval;
        }

        private sealed class Builder
        {
            private readonly RuneCatalog catalog;
            private readonly CircuitPatternInstance pattern;
            private readonly IReadOnlyDictionary<int, string> runes, primary, secondary;
            private readonly CompiledCircuit result = new CompiledCircuit();
            private readonly List<CompiledExecutionStep> steps = new List<CompiledExecutionStep>();
            private readonly List<string> keywords = new List<string>(), tags = new List<string>();
            private readonly List<CircuitMaterialRequirement> materials = new List<CircuitMaterialRequirement>();
            private double basePower = 1;
            private int visited;

            internal Builder(RuneCatalog catalog, CircuitPatternInstance pattern, IReadOnlyDictionary<int, string> runes,
                IReadOnlyDictionary<int, string> primary, IReadOnlyDictionary<int, string> secondary)
            {
                this.catalog = catalog;
                this.pattern = pattern;
                this.runes = runes;
                this.primary = primary;
                this.secondary = secondary;
            }

            internal CompiledCircuit Compile()
            {
                if (!catalog.Patterns.TryGetValue(pattern.PatternId, out var def) || def != pattern.Definition)
                    throw new InvalidOperationException("Pattern belongs to another catalog.");
                ValidateKeys(primary);
                ValidateKeys(secondary);
                result.IndiscriminateTrigger = def.IndiscriminateTrigger || pattern.IsLocked;
                result.TotalInstabilityChance = pattern.CrackedSlotIndices.Count * catalog.EngravingPolicy.CrackedSlotInstability;
                var trigger = pattern.Slots[pattern.TriggerSlotIndex];
                for (int i = trigger.ParentIndex; i >= 0; i = pattern.Slots[i].ParentIndex)
                {
                    if (!runes.ContainsKey(i)) continue;
                    RuneDefinition rune = Read(i);
                    if (primary?.ContainsKey(i) == true || secondary?.ContainsKey(i) == true)
                        throw Error(i, "Sensor slots cannot consume items.");
                    Budget(rune, 1);
                    switch (rune.PreTriggerEffect)
                    {
                        case RunePreTriggerEffect.InvertAllegianceToAlly: result.InvertAllegianceToAlly = true; break;
                        case RunePreTriggerEffect.RoomWideSensor: result.RoomWideSensor = true; break;
                        case RunePreTriggerEffect.StealthFromSappers: result.StealthFromSappers = true; break;
                        case RunePreTriggerEffect.Accumulate:
                            result.RequiredTriggerAccumulations = checked(result.RequiredTriggerAccumulations * rune.Accumulations);
                            break;
                        case RunePreTriggerEffect.Delay: result.TriggerDelaySeconds += rune.DelaySeconds; break;
                        default: throw Error(i, "Rune cannot modify a trigger.");
                    }
                }
                CheckFinite(result.TriggerDelaySeconds);
                if (result.IndiscriminateTrigger) result.InvertAllegianceToAlly = false;
                basePower = 1 + (def.IndiscriminateTrigger ? def.IndiscriminatePowerBonus : 0);
                var branch = new Branch { Power = basePower,
                    Range = 1, Cost = 1, Split = 1, Charges = 1, Absorb = -1, Burst = 1 };
                foreach (int child in trigger.ChildIndices) Visit(child, branch);
                if (visited != runes.Count) throw new InvalidOperationException("Occupied trigger, unreachable or invalid slot.");
                result.AccumulationPeriod = checked(result.AccumulationPeriod * result.RequiredTriggerAccumulations);
                result.Steps = Array.AsReadOnly(steps.ToArray());
                result.MaterialRequirements = materials.AsReadOnly();
                result.PredictedKeywords = keywords.AsReadOnly();
                result.EnvironmentalTags = tags.AsReadOnly();
                result.TotalInstabilityChance = Math.Min(1, result.TotalInstabilityChance);
                CheckFinite(result.CooldownMultiplier * catalog.EngravingPolicy.DefaultOnHitCooldownSeconds);
                RunePreviewSimulator.Predict(result, catalog);
                return result;
            }

            private void ValidateKeys(IReadOnlyDictionary<int, string> map)
            {
                if (map == null) return;
                foreach (var pair in map)
                    if (string.IsNullOrWhiteSpace(pair.Value) || !runes.ContainsKey(pair.Key))
                        throw Error(pair.Key, "Material without a rune or item id.");
            }

            private RuneDefinition Read(int index)
            {
                visited++;
                if (runes[index] == null || !catalog.Runes.TryGetValue(runes[index], out var rune))
                    throw Error(index, "Unknown rune " + runes[index]);
                return rune;
            }

            private void Budget(RuneDefinition rune, double cost)
            {
                result.TotalOutputCost += rune.OutputCost * cost;
                result.TotalMassGrams = checked(result.TotalMassGrams + rune.MassBudgetGrams);
                result.TotalInstabilityChance += rune.InstabilityContribution;
                result.CooldownMultiplier *= rune.CooldownMultiplier;
                CheckFinite(result.TotalOutputCost);
                CheckFinite(result.CooldownMultiplier);
            }

            // Copy branch state on each edge so sibling modifiers cannot leak across a fork.
            private void Visit(int i, Branch b)
            {
                var slot = pattern.Slots[i];
                if (runes.ContainsKey(i))
                {
                    var rune = Read(i);
                    var effect = rune.PostTriggerEffect;
                    var first = Item(i, rune, primary);
                    var second = Item(i, rune, secondary);
                    if (second != null && (first == null || !b.Mix || rune.Category != RuneCategory.Action))
                        throw Error(i, "Second item requires DoubleMix and a primary action item.");
                    if (first == null && rune.AcceptsMaterialItem && !rune.MaterialOptional)
                        throw Error(i, "Required material is missing.");
                    b.Power *= rune.PowerMultiplier;
                    b.Range *= rune.RangeMultiplier;
                    if (effect == Conservation) b.Cost *= rune.CostMultiplier;
                    Budget(rune, b.Cost * b.Split * b.Burst);
                    switch (effect)
                    {
                        case FriendFoe: b.FriendlySafe = true; break;
                        case RoomResonance:
                            b.Room = true;
                            b.FriendlySafe |= pattern.CorruptionBonusKind == CorruptionBonusKind.RoomResonanceAllySafe;
                            break;
                        case NonLethalStun: b.Stun = true; break;
                        case DoubleMix: b.Mix = true; break;
                        case MultiSplit: b.Split = checked(b.Split * rune.SplitCount); break;
                        case Chain: b.Chain = checked(b.Chain + rune.ChainTargets); break;
                        case Bounce: b.Bounce = checked(b.Bounce + rune.BounceCount); break;
                        case Burst:
                            b.Burst = Math.Min(6, checked(b.Burst + rune.BurstCount - 1));
                            b.BurstInterval = b.BurstInterval > 0
                                ? Math.Min(b.BurstInterval, rune.BurstIntervalSeconds)
                                : rune.BurstIntervalSeconds;
                            break;
                        case Delay: b.Delay += rune.DelaySeconds; break;
                        case Conservation: break;
                        case UnstableAmplify: break;
                        case BioSiphon:
                            b.Health += rune.HealthCost;
                            b.Fear += rune.FearCost;
                            b.Cost = 0;
                            break;
                        case AccumulateCompress:
                            b.Charges = checked(b.Charges * rune.Accumulations);
                            b.Power *= rune.Accumulations;
                            break;
                        case Relay:
                            if (result.HasRelay || slot.ChildIndices.Count != 0)
                                throw Error(i, "Relay must be a single terminal slot.");
                            result.RelaySlotIndex = i;
                            b.Split = 1;
                            b.Burst = 1;
                            b.BurstInterval = 0;
                            Emit(i, rune, b, null, null);
                            break;
                        case AbsorbConvert:
                            b.Burst = 1;
                            b.BurstInterval = 0;
                            Emit(i, rune, b, null, null);
                            b.Absorb = steps.Count - 1;
                            break;
                        default:
                            Emit(i, rune, b, first, second);
                            ResetActionModifiers(ref b);
                            break;
                    }
                }
                foreach (int child in slot.ChildIndices) Visit(child, b);
            }

            // Modifiers (except cumulative Delay) apply only to the immediately following emitted effect on a linear path.
            // Because Visit copies Branch per child edge, a Y-fork still shares pre-fork modifiers across every branch.
            private void ResetActionModifiers(ref Branch b)
            {
                b.FriendlySafe = false;
                b.Room = false;
                b.Stun = false;
                b.Mix = false;
                b.Split = 1;
                b.Charges = 1;
                b.Absorb = -1;
                b.Chain = 0;
                b.Bounce = 0;
                b.Burst = 1;
                b.BurstInterval = 0;
                b.Power = basePower;
                b.Range = 1;
                b.Cost = 1;
                b.Health = 0;
                b.Fear = 0;
            }

            private MaterialItemDescriptor Item(int i, RuneDefinition rune, IReadOnlyDictionary<int, string> map)
            {
                if (map == null || !map.TryGetValue(i, out string id)) return null;
                if (!rune.AcceptsMaterialItem || !catalog.Materials.TryGetValue(id, out var item))
                    throw Error(i, "Unsupported material " + id);
                return item;
            }

            private void Emit(int i, RuneDefinition rune, Branch b, MaterialItemDescriptor first, MaterialItemDescriptor second)
            {
                int shots = Math.Max(1, b.Burst);
                int copies = pattern.CorruptionBonusKind == CorruptionBonusKind.FixedMultiSplitCost ? 1 : b.Split;
                int units = first == null || b.Health + b.Fear > 0 || rune.BaseMaterialUnits == 0 ? 0 :
                    Math.Max(1, checked((int)Math.Ceiling(rune.BaseMaterialUnits * b.Cost * copies)));
                var applied = new List<string>();
                var environment = new List<string>();
                AddMaterial(first, checked(units * shots), applied, environment);
                AddMaterial(second, checked(units * shots), applied, environment);
                bool forcedFirst = first != null && !rune.MatchesPreferredMaterial(first);
                bool forcedSecond = second != null && !rune.MatchesPreferredMaterial(second);
                bool forced = forcedFirst || forcedSecond;
                if (forced)
                {
                    // Improvising a non-preferred solid into Spray/Vaporize grinds or sublimates it into blinding dust/shrapnel,
                    // adding Noita-style instability risk while letting any world item (dirt, stone, wood, etc.) be socketed.
                    bool forcedSolid = (forcedFirst && !first.IsFluid) || (forcedSecond && !second.IsFluid);
                    if (rune.PostTriggerEffect == Spray && forcedSolid)
                    {
                        result.TotalInstabilityChance += 0.10;
                        AddUnique(applied, "#combat-darkness");
                        AddUnique(environment, "#dust");
                    }
                    else if (rune.PostTriggerEffect == Vaporize && forcedSolid)
                    {
                        result.TotalInstabilityChance += 0.15;
                        AddUnique(applied, "#combat-darkness");
                        AddUnique(environment, "#dust");
                    }
                    else if (rune.PostTriggerEffect == Explode && forcedSolid)
                    {
                        AddUnique(environment, "#shrapnel");
                    }
                }
                if (first != null && second != null)
                {
                    bool a = RuneRules.Overlap(first.ReactivePairTags, second.Tags);
                    bool c = RuneRules.Overlap(second.ReactivePairTags, first.Tags);
                    result.TotalInstabilityChance += Math.Max(a ? first.InstabilityBonus : 0, c ? second.InstabilityBonus : 0);
                }
                AddUnique(applied, rune.StatusKeyword);
                foreach (string keyword in applied) AddUnique(keywords, keyword);
                foreach (string tag in environment) AddUnique(tags, tag);
                double power = b.Power * (1 + (first?.BonusPower ?? 0) + (second?.BonusPower ?? 0));
                CheckFinite(power);
                CheckFinite(b.Range);
                CheckFinite(b.Delay + (shots - 1) * b.BurstInterval + result.TriggerDelaySeconds);
                CheckFinite(b.Health + b.Fear);
                result.AccumulationPeriod = Lcm(result.AccumulationPeriod, b.Charges);
                var roApplied = applied.AsReadOnly();
                var roEnv = environment.AsReadOnly();
                for (int shot = 0; shot < shots; shot++)
                {
                    if (steps.Count >= CircuitExecutionEngine.MaxCompiledSteps)
                        throw Error(i, "Circuit exceeds maximum scheduled steps.");
                    steps.Add(new CompiledExecutionStep {
                        SlotIndex = i, Rune = rune, PrimaryItem = first, SecondaryItem = second, UnitsPerItem = units,
                        SplitCount = b.Split, ChainTargets = b.Chain, BounceCount = b.Bounce,
                        BurstIndex = shot, BurstTotal = shots,
                        RoomWide = b.Room, ExcludeAlliesAndCaptives = b.FriendlySafe,
                        NonLethalStun = b.Stun || first?.IsNonLethal == true || second?.IsNonLethal == true,
                        ForcedMaterialImprovisation = forced,
                        PowerMultiplier = power, RangeMultiplier = b.Range, DelaySeconds = b.Delay + shot * b.BurstInterval,
                        RequiredAccumulations = b.Charges, BioHealthCost = b.Health, BioFearCost = b.Fear,
                        AppliedKeywords = roApplied, EnvironmentalTags = roEnv, AbsorbStep = b.Absorb
                    });
                }
            }

            private void AddMaterial(MaterialItemDescriptor item, int units, List<string> applied, List<string> environment)
            {
                if (item == null) return;
                AddUnique(applied, item.PrimaryKeyword);
                foreach (string tag in item.Tags) AddUnique(environment, tag);
                if (units == 0) return;
                result.TotalMassGrams = checked(result.TotalMassGrams + item.UnitMassGrams * units);
                for (int i = 0; i < materials.Count; i++)
                {
                    if (materials[i].ItemId != item.ItemId) continue;
                    materials[i] = new CircuitMaterialRequirement(item.ItemId, checked(materials[i].Units + units));
                    return;
                }
                materials.Add(new CircuitMaterialRequirement(item.ItemId, units));
            }

            private static void AddUnique(List<string> entries, string value)
            {
                if (value != null && !entries.Contains(value)) entries.Add(value);
            }

            private static int Lcm(int a, int b)
            {
                int x = a, y = b;
                while (y != 0) { int r = x % y; x = y; y = r; }
                return checked(a / x * b);
            }

            private static void CheckFinite(double n)
            {
                if (!RuneRules.Finite(n)) throw new OverflowException();
            }

            private static InvalidOperationException Error(int index, string message) =>
                new InvalidOperationException("Slot " + index + ": " + message);
        }
    }
}
