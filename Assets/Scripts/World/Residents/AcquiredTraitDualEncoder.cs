using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEngine;

namespace DungeonStory.World.Residents
{
    public sealed class AcquiredTraitEffectPart
    {
        public string Id { get; }
        public string SoType { get; }
        public string Target { get; }
        public double Factor { get; }
        public double BaseMoodOffset { get; }
        public double DistressLossScale { get; }
        public double BreakdownChanceScale { get; }
        public string Label { get; }
        public string Group { get; }
        public float Power { get; }
        public string Rarity { get; }
        public IReadOnlyDictionary<string, float> SemanticWeights { get; }
        public IReadOnlyDictionary<string, float> OpenTags { get; }

        public bool IsRare => string.Equals(Rarity, "rare", StringComparison.OrdinalIgnoreCase);

        public AcquiredTraitEffectPart(
            string id,
            string soType,
            string target,
            double factor,
            double baseMoodOffset,
            double distressLossScale,
            double breakdownChanceScale,
            string label,
            string group,
            float power,
            string rarity,
            IReadOnlyDictionary<string, float> semanticWeights,
            IReadOnlyDictionary<string, float> openTags = null)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Missing effect part id.", nameof(id));
            if (string.IsNullOrWhiteSpace(soType)) throw new ArgumentException("Missing effect part soType.", nameof(soType));
            if (string.IsNullOrWhiteSpace(label)) throw new ArgumentException("Missing effect part label.", nameof(label));
            Id = id;
            SoType = soType;
            Target = target ?? string.Empty;
            Factor = factor;
            BaseMoodOffset = baseMoodOffset;
            DistressLossScale = distressLossScale;
            BreakdownChanceScale = breakdownChanceScale;
            Label = label;
            Group = group ?? string.Empty;
            Power = power;
            Rarity = string.IsNullOrWhiteSpace(rarity) ? "common" : rarity;
            SemanticWeights = semanticWeights ?? EmptyTags;
            OpenTags = openTags ?? EmptyTags;
        }

        private static readonly IReadOnlyDictionary<string, float> EmptyTags = new Dictionary<string, float>(0);
    }

    public sealed class AcquiredTraitInferenceResult
    {
        public string Title { get; }
        public string AwakeningLine { get; }
        public IReadOnlyList<string> SelectedPartIds { get; }
        public IReadOnlyList<string> SelectedPartLabels { get; }
        public float[] PersonalityDeltas { get; }
        public float NetPower { get; }
        public float TopPartProbability { get; }

        internal AcquiredTraitInferenceResult(
            string title,
            string awakeningLine,
            string[] partIds,
            string[] partLabels,
            float[] personalityDeltas,
            float netPower,
            float topPartProbability)
        {
            Title = title;
            AwakeningLine = awakeningLine;
            SelectedPartIds = partIds;
            SelectedPartLabels = partLabels;
            PersonalityDeltas = personalityDeltas;
            NetPower = netPower;
            TopPartProbability = topPartProbability;
        }
    }

    // Pure-C# runtime for DistilledLifeAI v4.4 (48D -> 112 -> 64 -> Dual-Encoder 32D + Title + PersonalityDelta + AwakeningLine).
    // Immutable once loaded; safe to share across worlds with zero external ML dependencies.
    public sealed class AcquiredTraitDualEncoder
    {
        public const string DefaultStreamingAssetsRelativePath = "AcquiredTraits/dungeonstory_distilled_life_ai_v4_4_dual_encoder.json.gz";
        private const int BaseTagCount = 25;

        private static readonly object DefaultLock = new();
        private static AcquiredTraitDualEncoder cachedDefault;
        private static string cachedDefaultPath;

        public int Version { get; }
        public string Architecture { get; }
        public int InputDim { get; }
        public int SemanticDim { get; }
        public float CalibrationT { get; }
        public float OpenTagResonanceAlpha { get; }
        public float BgCenteringBeta { get; }
        public float RareBoost { get; }
        public float ProbThreshold { get; }
        public float NegProbThreshold { get; }
        public IReadOnlyList<string> Features { get; }
        public IReadOnlyList<string> SemanticTags { get; }
        public IReadOnlyList<string> PersonalityAxes { get; }
        public IReadOnlyList<AcquiredTraitEffectPart> EffectParts { get; }
        public IReadOnlyList<string> TitlePrefixes { get; }
        public IReadOnlyList<string> TitleSuffixes { get; }
        public int AwakeningLineCount => awakeningTexts.Length;

        private readonly Dictionary<string, int> semanticIndex;
        private readonly Dictionary<string, AcquiredTraitEffectPart> partsById;
        private readonly float[] residentMeanEmb;
        private readonly float partLogitScale;
        private readonly float partBias;

        private readonly float[] fc1W, fc1B;
        private readonly float[] fc2W, fc2B;
        private readonly float[] narW, narB;
        private readonly float[] resPartW, resPartB;
        private readonly float[] partFc1W, partFc1B;
        private readonly float[] partFc2W, partFc2B;
        private readonly float[] preW, preB;
        private readonly float[] sufW, sufB;
        private readonly float[] delW, delB;

        private readonly float[] vanillaPartEmbs; // [numParts * 32]
        private readonly float[] vanillaBgDelta;  // [numParts]
        private readonly string[] awakeningTexts;
        private readonly sbyte[] awakeningEmbs;   // [numLines * 32]

        public static bool TryLoadDefault(out AcquiredTraitDualEncoder model)
        {
            string fullPath = Path.Combine(Application.streamingAssetsPath, DefaultStreamingAssetsRelativePath);
            if (!File.Exists(fullPath))
            {
                model = null;
                return false;
            }
            lock (DefaultLock)
            {
                if (cachedDefault != null && string.Equals(cachedDefaultPath, fullPath, StringComparison.OrdinalIgnoreCase))
                {
                    model = cachedDefault;
                    return true;
                }
                cachedDefault = LoadFromGzipFile(fullPath);
                cachedDefaultPath = fullPath;
                model = cachedDefault;
                return true;
            }
        }

        public static AcquiredTraitDualEncoder LoadFromGzipFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Missing dual-encoder bundle path.", nameof(path));
            return LoadFromGzipBytes(File.ReadAllBytes(path));
        }

        public static AcquiredTraitDualEncoder LoadFromGzipBytes(byte[] gzipBytes)
        {
            if (gzipBytes == null || gzipBytes.Length == 0) throw new ArgumentException("Empty gzip bundle.", nameof(gzipBytes));
            using var input = new MemoryStream(gzipBytes);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, Encoding.UTF8);
            return LoadFromJson(reader.ReadToEnd());
        }

        public static AcquiredTraitDualEncoder LoadFromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("Empty dual-encoder JSON.", nameof(json));
            var root = MiniJson.ParseObject(json);
            return new AcquiredTraitDualEncoder(root);
        }

        private AcquiredTraitDualEncoder(Dictionary<string, object> root)
        {
            Version = ReadInt(root, "version");
            Architecture = ReadString(root, "architecture");
            CalibrationT = ReadFloat(root, "calibration_T", 0.85f);
            OpenTagResonanceAlpha = ReadFloat(root, "open_tag_resonance_alpha", 4.8f);
            BgCenteringBeta = ReadFloat(root, "bg_centering_beta", 0.6f);
            RareBoost = ReadFloat(root, "rare_boost", 5.2f);
            ProbThreshold = ReadFloat(root, "prob_threshold", 0.18f);
            NegProbThreshold = ReadFloat(root, "neg_prob_threshold", 0.12f);

            var features = ReadStringArray(root, "features");
            var semTags = ReadStringArray(root, "semantic_tags");
            var pAxes = ReadStringArray(root, "personality_axes");
            var prefixes = ReadStringArray(root, "title_prefixes");
            var suffixes = ReadStringArray(root, "title_suffixes");

            Features = features;
            SemanticTags = semTags;
            PersonalityAxes = pAxes;
            TitlePrefixes = prefixes;
            TitleSuffixes = suffixes;
            InputDim = features.Length;
            SemanticDim = semTags.Length;

            if (InputDim != 48) throw new InvalidOperationException($"Expected 48D dual-encoder input, found {InputDim}.");
            if (SemanticDim < BaseTagCount + 2) throw new InvalidOperationException($"Expected >= 27 semantic tags, found {SemanticDim}.");

            semanticIndex = new Dictionary<string, int>(SemanticDim, StringComparer.Ordinal);
            for (int i = 0; i < SemanticDim; i++) semanticIndex[semTags[i]] = i;

            var partsList = ReadArray(root, "effect_parts");
            var parts = new AcquiredTraitEffectPart[partsList.Count];
            partsById = new Dictionary<string, AcquiredTraitEffectPart>(parts.Length, StringComparer.Ordinal);
            for (int i = 0; i < parts.Length; i++)
            {
                var p = ParsePart((Dictionary<string, object>)partsList[i]);
                parts[i] = p;
                partsById[p.Id] = p;
            }
            EffectParts = parts;

            residentMeanEmb = root.TryGetValue("resident_mean_emb", out var meanObj)
                ? ReadFloatVector((List<object>)meanObj, 32)
                : new float[32];

            var weights = (Dictionary<string, object>)root["weights"];
            partLogitScale = Mathf.Min(Mathf.Exp(ReadFloat(weights, "part_logit_scale", 1.87f)), 16f);
            partBias = ReadFloat(weights, "part_bias", -1.8f);

            fc1W = ReadMatrix(weights, "fc1.weight", 112, InputDim);
            fc1B = ReadVector(weights, "fc1.bias", 112);
            fc2W = ReadMatrix(weights, "fc2.weight", 64, 112);
            fc2B = ReadVector(weights, "fc2.bias", 64);
            narW = ReadMatrix(weights, "nar_proj.weight", 32, 64);
            narB = ReadVector(weights, "nar_proj.bias", 32);
            resPartW = ReadMatrix(weights, "res_part_proj.weight", 32, 64);
            resPartB = ReadVector(weights, "res_part_proj.bias", 32);
            partFc1W = ReadMatrix(weights, "part_fc1.weight", 64, SemanticDim);
            partFc1B = ReadVector(weights, "part_fc1.bias", 64);
            partFc2W = ReadMatrix(weights, "part_fc2.weight", 32, 64);
            partFc2B = ReadVector(weights, "part_fc2.bias", 32);
            preW = ReadMatrix(weights, "prefix_head.weight", prefixes.Length, 64);
            preB = ReadVector(weights, "prefix_head.bias", prefixes.Length);
            sufW = ReadMatrix(weights, "suffix_head.weight", suffixes.Length, 64);
            sufB = ReadVector(weights, "suffix_head.bias", suffixes.Length);
            delW = ReadMatrix(weights, "delta_head.weight", pAxes.Length, 64);
            delB = ReadVector(weights, "delta_head.bias", pAxes.Length);

            var linesList = ReadArray(root, "awakening_lines");
            awakeningTexts = new string[linesList.Count];
            awakeningEmbs = new sbyte[linesList.Count * 32];
            for (int i = 0; i < linesList.Count; i++)
            {
                var row = (Dictionary<string, object>)linesList[i];
                awakeningTexts[i] = ReadString(row, "text");
                var emb = (List<object>)row["emb_i8"];
                if (emb.Count != 32) throw new InvalidOperationException("Awakening line embedding must be 32D.");
                int offset = i * 32;
                for (int d = 0; d < 32; d++)
                    awakeningEmbs[offset + d] = (sbyte)Math.Clamp(Convert.ToInt32(emb[d], CultureInfo.InvariantCulture), -127, 127);
            }

            // Precompute normalized 32D part embeddings and Zero-Shot background centering deltas once at load time.
            vanillaPartEmbs = new float[parts.Length * 32];
            for (int i = 0; i < parts.Length; i++)
                EncodePartInto(parts[i], vanillaPartEmbs, i * 32);
            vanillaBgDelta = ComputeBackgroundDeltas(parts, vanillaPartEmbs);
        }

        public bool TryFindPart(string partId, out AcquiredTraitEffectPart part) =>
            partsById.TryGetValue(partId ?? string.Empty, out part);

        public AcquiredTraitInferenceResult Evaluate(
            float[] features48,
            ISet<string> ownedPartIds = null,
            ISet<string> ownedTitles = null,
            ISet<string> ownedAwakeningLines = null,
            bool allowRare = true,
            IReadOnlyList<AcquiredTraitEffectPart> extraParts = null,
            IReadOnlyDictionary<string, float> openTags = null)
        {
            if (features48 == null || features48.Length != InputDim)
                throw new ArgumentException($"Expected {InputDim}D feature vector.", nameof(features48));

            // 1. Shared Resident Encoder: 48 -> 112 (ReLU) -> 64 (ReLU)
            var h1 = new float[112];
            LinearRelu(features48, fc1W, fc1B, h1, 112, InputDim);
            var h2 = new float[64];
            LinearRelu(h1, fc2W, fc2B, h2, 64, 112);

            // 2. Dual Projections (32D L2-normalized)
            var narQ = new float[32];
            Linear(h2, narW, narB, narQ, 32, 64);
            NormalizeInPlace(narQ, 0, 32);

            var resPartQ = new float[32];
            Linear(h2, resPartW, resPartB, resPartQ, 32, 64);
            NormalizeInPlace(resPartQ, 0, 32);

            // 3. Candidate Part Scoring (vanilla + optional zero-shot modded parts)
            int vanillaCount = EffectParts.Count;
            int extraCount = extraParts?.Count ?? 0;
            int totalParts = vanillaCount + extraCount;

            var candidates = extraCount == 0 ? EffectParts : CombineParts(EffectParts, extraParts);
            float[] partEmbs;
            float[] bgDeltas;
            if (extraCount == 0)
            {
                partEmbs = vanillaPartEmbs;
                bgDeltas = vanillaBgDelta;
            }
            else
            {
                partEmbs = new float[totalParts * 32];
                Array.Copy(vanillaPartEmbs, partEmbs, vanillaPartEmbs.Length);
                for (int i = 0; i < extraCount; i++)
                    EncodePartInto(extraParts[i], partEmbs, (vanillaCount + i) * 32);
                bgDeltas = ComputeBackgroundDeltas(candidates, partEmbs);
            }

            var probs = new float[totalParts];
            for (int k = 0; k < totalParts; k++)
            {
                float dot = Dot32(resPartQ, 0, partEmbs, k * 32);
                float logit = dot * partLogitScale + partBias - BgCenteringBeta * bgDeltas[k];
                if (openTags != null && openTags.Count > 0 && candidates[k].OpenTags.Count > 0)
                {
                    float num = 0f, den = 0f;
                    foreach (var pair in candidates[k].OpenTags)
                    {
                        den += Math.Abs(pair.Value);
                        if (openTags.TryGetValue(pair.Key, out float activeWeight))
                            num += activeWeight * pair.Value;
                    }
                    if (den > 1e-6f)
                        logit += OpenTagResonanceAlpha * Mathf.Clamp01(num / den);
                }
                probs[k] = Sigmoid(logit / CalibrationT);
            }

            // 4. Balanced Part Selection (1..2 positive parts + optional 1 drawback part, mutually exclusive groups)
            var order = new int[totalParts];
            for (int i = 0; i < totalParts; i++) order[i] = i;
            Array.Sort(order, (a, b) => probs[b].CompareTo(probs[a]));

            var selectedIds = new List<string>(3);
            var selectedLabels = new List<string>(3);
            var usedGroups = new HashSet<string>(StringComparer.Ordinal);
            float netPower = 0f;
            float topPosProb = 0f;
            int posPicked = 0;
            bool rarePicked = false;

            for (int i = 0; i < order.Length && posPicked < 2; i++)
            {
                int idx = order[i];
                var part = candidates[idx];
                if (part.Power <= 0f) continue;
                if (part.IsRare && (!allowRare || rarePicked)) continue;
                if (ownedPartIds != null && ownedPartIds.Contains(part.Id)) continue;
                if (!string.IsNullOrEmpty(part.Group) && usedGroups.Contains(part.Group)) continue;

                float threshold = posPicked == 0 ? ProbThreshold : Math.Max(ProbThreshold, 0.24f);
                if (probs[idx] < threshold) continue;
                if (posPicked > 0 && netPower + part.Power > 1.85f) continue;

                selectedIds.Add(part.Id);
                selectedLabels.Add(part.Label);
                if (!string.IsNullOrEmpty(part.Group)) usedGroups.Add(part.Group);
                netPower += part.Power;
                if (posPicked == 0) topPosProb = probs[idx];
                if (part.IsRare) rarePicked = true;
                posPicked++;
            }

            // Guarantee at least 1 positive part even if every probability was slightly below threshold.
            if (posPicked == 0)
            {
                for (int i = 0; i < order.Length; i++)
                {
                    int idx = order[i];
                    var part = candidates[idx];
                    if (part.Power <= 0f || (part.IsRare && !allowRare)) continue;
                    if (ownedPartIds != null && ownedPartIds.Contains(part.Id)) continue;
                    selectedIds.Add(part.Id);
                    selectedLabels.Add(part.Label);
                    if (!string.IsNullOrEmpty(part.Group)) usedGroups.Add(part.Group);
                    netPower += part.Power;
                    topPosProb = probs[idx];
                    break;
                }
            }

            // Optional drawback part (at most 1) when strongly signaled and net power stays positive.
            for (int i = 0; i < order.Length; i++)
            {
                int idx = order[i];
                var part = candidates[idx];
                if (part.Power >= 0f) continue;
                if (probs[idx] < NegProbThreshold) break;
                if (ownedPartIds != null && ownedPartIds.Contains(part.Id)) continue;
                if (!string.IsNullOrEmpty(part.Group) && usedGroups.Contains(part.Group)) continue;
                if (netPower + part.Power < 0.25f) continue;
                selectedIds.Add(part.Id);
                selectedLabels.Add(part.Label);
                netPower += part.Power;
                break;
            }

            // 5. Title Composition (avoid duplicating an already-owned title on the same resident)
            var preLogits = new float[TitlePrefixes.Count];
            var sufLogits = new float[TitleSuffixes.Count];
            Linear(h2, preW, preB, preLogits, preLogits.Length, 64);
            Linear(h2, sufW, sufB, sufLogits, sufLogits.Length, 64);

            string bestTitle = null;
            float bestTitleScore = float.NegativeInfinity;
            for (int pi = 0; pi < preLogits.Length; pi++)
            {
                for (int si = 0; si < sufLogits.Length; si++)
                {
                    float score = preLogits[pi] + sufLogits[si];
                    if (score <= bestTitleScore) continue;
                    string candidateTitle = TitlePrefixes[pi] + " " + TitleSuffixes[si];
                    if (ownedTitles != null && ownedTitles.Contains(candidateTitle)) continue;
                    bestTitleScore = score;
                    bestTitle = candidateTitle;
                }
            }
            bestTitle ??= TitlePrefixes[0] + " " + TitleSuffixes[0];

            // 6. Personality Delta (5D, tanh * 0.6, keep meaningful shifts |d| >= 0.08 quantized to 0.05)
            var rawDeltas = new float[PersonalityAxes.Count];
            Linear(h2, delW, delB, rawDeltas, rawDeltas.Length, 64);
            var cleanDeltas = new float[rawDeltas.Length];
            for (int i = 0; i < rawDeltas.Length; i++)
            {
                float d = (float)Math.Tanh(rawDeltas[i]) * 0.6f;
                cleanDeltas[i] = Math.Abs(d) >= 0.08f ? Mathf.Round(d * 20f) / 20f : 0f;
            }

            // 7. Semantic Awakening Journal Line (32D cosine similarity against int8 line pool)
            string bestLine = awakeningTexts.Length > 0 ? awakeningTexts[0] : string.Empty;
            float bestLineScore = float.NegativeInfinity;
            for (int i = 0; i < awakeningTexts.Length; i++)
            {
                if (ownedAwakeningLines != null && ownedAwakeningLines.Contains(awakeningTexts[i])) continue;
                int offset = i * 32;
                float score = 0f;
                for (int d = 0; d < 32; d++) score += narQ[d] * awakeningEmbs[offset + d];
                if (score > bestLineScore)
                {
                    bestLineScore = score;
                    bestLine = awakeningTexts[i];
                }
            }

            return new AcquiredTraitInferenceResult(
                bestTitle,
                bestLine,
                selectedIds.ToArray(),
                selectedLabels.ToArray(),
                cleanDeltas,
                netPower,
                topPosProb);
        }

        private void EncodePartInto(AcquiredTraitEffectPart part, float[] destination, int offset)
        {
            var sem = new float[SemanticDim];
            foreach (var pair in part.SemanticWeights)
            {
                if (semanticIndex.TryGetValue(pair.Key, out int idx) && idx < BaseTagCount)
                    sem[idx] = pair.Value;
            }
            if (semanticIndex.TryGetValue("is_positive", out int posIdx))
                sem[posIdx] = part.Power > 0f ? 1f : -1f;
            if (semanticIndex.TryGetValue("power_norm", out int pwIdx))
                sem[pwIdx] = Mathf.Clamp(part.Power / 1.5f, -1f, 1f);

            var p1 = new float[64];
            LinearRelu(sem, partFc1W, partFc1B, p1, 64, SemanticDim);
            LinearInto(p1, partFc2W, partFc2B, destination, offset, 32, 64);
            NormalizeInPlace(destination, offset, 32);
        }

        private float[] ComputeBackgroundDeltas(IReadOnlyList<AcquiredTraitEffectPart> parts, float[] partEmbs)
        {
            int n = parts.Count;
            var bg = new float[n];
            var posVals = new List<float>(n);
            var negVals = new List<float>(n);
            for (int k = 0; k < n; k++)
            {
                float v = Dot32(residentMeanEmb, 0, partEmbs, k * 32) * partLogitScale + partBias;
                bg[k] = v;
                if (parts[k].Power > 0f) posVals.Add(v);
                else if (parts[k].Power < 0f) negVals.Add(v);
            }
            float posMed = Median(posVals);
            float negMed = Median(negVals);
            var delta = new float[n];
            for (int k = 0; k < n; k++)
            {
                if (parts[k].Power > 0f) delta[k] = bg[k] - posMed;
                else if (parts[k].Power < 0f) delta[k] = bg[k] - negMed;
            }
            return delta;
        }

        private static float Median(List<float> vals)
        {
            if (vals.Count == 0) return 0f;
            vals.Sort();
            int mid = vals.Count / 2;
            return (vals.Count & 1) == 1 ? vals[mid] : 0.5f * (vals[mid - 1] + vals[mid]);
        }

        private static IReadOnlyList<AcquiredTraitEffectPart> CombineParts(
            IReadOnlyList<AcquiredTraitEffectPart> a, IReadOnlyList<AcquiredTraitEffectPart> b)
        {
            var combined = new AcquiredTraitEffectPart[a.Count + b.Count];
            for (int i = 0; i < a.Count; i++) combined[i] = a[i];
            for (int i = 0; i < b.Count; i++) combined[a.Count + i] = b[i];
            return combined;
        }

        private static void LinearRelu(float[] x, float[] w, float[] b, float[] dst, int outDim, int inDim)
        {
            for (int o = 0; o < outDim; o++)
            {
                float sum = b[o];
                int row = o * inDim;
                for (int i = 0; i < inDim; i++) sum += w[row + i] * x[i];
                dst[o] = sum > 0f ? sum : 0f;
            }
        }

        private static void Linear(float[] x, float[] w, float[] b, float[] dst, int outDim, int inDim)
        {
            LinearInto(x, w, b, dst, 0, outDim, inDim);
        }

        private static void LinearInto(float[] x, float[] w, float[] b, float[] dst, int offset, int outDim, int inDim)
        {
            for (int o = 0; o < outDim; o++)
            {
                float sum = b[o];
                int row = o * inDim;
                for (int i = 0; i < inDim; i++) sum += w[row + i] * x[i];
                dst[offset + o] = sum;
            }
        }

        private static void NormalizeInPlace(float[] vec, int offset, int len)
        {
            float sq = 0f;
            for (int i = 0; i < len; i++) { float v = vec[offset + i]; sq += v * v; }
            float inv = sq > 1e-12f ? 1f / Mathf.Sqrt(sq) : 0f;
            for (int i = 0; i < len; i++) vec[offset + i] *= inv;
        }

        private static float Dot32(float[] a, int aOff, float[] b, int bOff)
        {
            float sum = 0f;
            for (int i = 0; i < 32; i++) sum += a[aOff + i] * b[bOff + i];
            return sum;
        }

        private static float Sigmoid(float x)
        {
            float c = Mathf.Clamp(x, -30f, 30f);
            return 1f / (1f + Mathf.Exp(-c));
        }

        private static AcquiredTraitEffectPart ParsePart(Dictionary<string, object> obj)
        {
            var sem = new Dictionary<string, float>(StringComparer.Ordinal);
            if (obj.TryGetValue("sem", out var semObj) && semObj is Dictionary<string, object> semDict)
                foreach (var pair in semDict) sem[pair.Key] = Convert.ToSingle(pair.Value, CultureInfo.InvariantCulture);

            Dictionary<string, float> openTags = null;
            if (obj.TryGetValue("open_tags", out var otObj))
            {
                openTags = new Dictionary<string, float>(StringComparer.Ordinal);
                if (otObj is List<object> list)
                    foreach (var item in list) openTags[Convert.ToString(item, CultureInfo.InvariantCulture)] = 1f;
                else if (otObj is Dictionary<string, object> dict)
                    foreach (var pair in dict) openTags[pair.Key] = Convert.ToSingle(pair.Value, CultureInfo.InvariantCulture);
            }

            return new AcquiredTraitEffectPart(
                ReadString(obj, "id"),
                ReadString(obj, "so_type"),
                obj.TryGetValue("target", out var tObj) ? Convert.ToString(tObj, CultureInfo.InvariantCulture) : string.Empty,
                ReadDouble(obj, "factor", 1.0),
                ReadDouble(obj, "baseMoodOffset", 0.0),
                ReadDouble(obj, "distressLossScale", 1.0),
                ReadDouble(obj, "breakdownChanceScale", 1.0),
                ReadString(obj, "label"),
                obj.TryGetValue("group", out var gObj) ? Convert.ToString(gObj, CultureInfo.InvariantCulture) : string.Empty,
                ReadFloat(obj, "power", 0f),
                obj.TryGetValue("rarity", out var rObj) ? Convert.ToString(rObj, CultureInfo.InvariantCulture) : "common",
                sem,
                openTags);
        }

        private static int ReadInt(Dictionary<string, object> d, string k) =>
            Convert.ToInt32(d[k], CultureInfo.InvariantCulture);

        private static float ReadFloat(Dictionary<string, object> d, string k, float fallback) =>
            d.TryGetValue(k, out var v) && v != null ? Convert.ToSingle(v, CultureInfo.InvariantCulture) : fallback;

        private static double ReadDouble(Dictionary<string, object> d, string k, double fallback) =>
            d.TryGetValue(k, out var v) && v != null ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : fallback;

        private static string ReadString(Dictionary<string, object> d, string k) =>
            (string)d[k] ?? throw new InvalidOperationException("Missing string field: " + k);

        private static List<object> ReadArray(Dictionary<string, object> d, string k) =>
            (List<object>)d[k];

        private static string[] ReadStringArray(Dictionary<string, object> d, string k)
        {
            var list = (List<object>)d[k];
            var arr = new string[list.Count];
            for (int i = 0; i < list.Count; i++) arr[i] = (string)list[i];
            return arr;
        }

        private static float[] ReadFloatVector(List<object> list, int expected)
        {
            if (list.Count != expected) throw new InvalidOperationException($"Expected vector length {expected}, found {list.Count}.");
            var arr = new float[expected];
            for (int i = 0; i < expected; i++) arr[i] = Convert.ToSingle(list[i], CultureInfo.InvariantCulture);
            return arr;
        }

        private static float[] ReadVector(Dictionary<string, object> weights, string key, int expected) =>
            ReadFloatVector((List<object>)weights[key], expected);

        private static float[] ReadMatrix(Dictionary<string, object> weights, string key, int rows, int cols)
        {
            var outer = (List<object>)weights[key];
            if (outer.Count != rows) throw new InvalidOperationException($"Weight {key} expected {rows} rows, found {outer.Count}.");
            var flat = new float[rows * cols];
            for (int r = 0; r < rows; r++)
            {
                var inner = (List<object>)outer[r];
                if (inner.Count != cols) throw new InvalidOperationException($"Weight {key}[{r}] expected {cols} cols, found {inner.Count}.");
                int rowOff = r * cols;
                for (int c = 0; c < cols; c++) flat[rowOff + c] = Convert.ToSingle(inner[c], CultureInfo.InvariantCulture);
            }
            return flat;
        }

        // Strict, zero-dependency RFC 8259 JSON parser for loading the gzipped dual-encoder bundle.
        private struct MiniJson
        {
            private readonly string s;
            private int pos;
            private MiniJson(string text) { s = text; pos = 0; }

            internal static Dictionary<string, object> ParseObject(string text)
            {
                var p = new MiniJson(text);
                p.SkipWs();
                var obj = p.ReadObject();
                p.SkipWs();
                if (p.pos != p.s.Length) throw new FormatException("Trailing characters in dual-encoder JSON.");
                return obj;
            }

            private object ReadValue()
            {
                SkipWs();
                if (pos >= s.Length) throw new FormatException("Unexpected end of JSON.");
                char c = s[pos];
                if (c == '{') return ReadObject();
                if (c == '[') return ReadArray();
                if (c == '"') return ReadString();
                if (c == 't') { Expect("true"); return true; }
                if (c == 'f') { Expect("false"); return false; }
                if (c == 'n') { Expect("null"); return null; }
                if (c == '-' || (c >= '0' && c <= '9')) return ReadNumber();
                throw new FormatException($"Unexpected JSON token '{c}' at {pos}.");
            }

            private Dictionary<string, object> ReadObject()
            {
                pos++; // '{'
                var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                SkipWs();
                if (pos < s.Length && s[pos] == '}') { pos++; return dict; }
                while (true)
                {
                    SkipWs();
                    if (pos >= s.Length || s[pos] != '"') throw new FormatException($"Expected JSON key at {pos}.");
                    string key = ReadString();
                    SkipWs();
                    if (pos >= s.Length || s[pos] != ':') throw new FormatException($"Expected ':' at {pos}.");
                    pos++;
                    dict[key] = ReadValue();
                    SkipWs();
                    if (pos >= s.Length) throw new FormatException("Unterminated JSON object.");
                    if (s[pos] == '}') { pos++; return dict; }
                    if (s[pos] != ',') throw new FormatException($"Expected ',' or '}}' at {pos}.");
                    pos++;
                }
            }

            private List<object> ReadArray()
            {
                pos++; // '['
                var list = new List<object>();
                SkipWs();
                if (pos < s.Length && s[pos] == ']') { pos++; return list; }
                while (true)
                {
                    list.Add(ReadValue());
                    SkipWs();
                    if (pos >= s.Length) throw new FormatException("Unterminated JSON array.");
                    if (s[pos] == ']') { pos++; return list; }
                    if (s[pos] != ',') throw new FormatException($"Expected ',' or ']' at {pos}.");
                    pos++;
                }
            }

            private string ReadString()
            {
                pos++; // '"'
                int start = pos;
                StringBuilder sb = null;
                while (pos < s.Length)
                {
                    char c = s[pos++];
                    if (c == '"')
                    {
                        if (sb == null) return s.Substring(start, pos - start - 1);
                        return sb.ToString();
                    }
                    if (c == '\\')
                    {
                        if (sb == null) { sb = new StringBuilder(); sb.Append(s, start, pos - start - 1); }
                        if (pos >= s.Length) throw new FormatException("Unterminated escape in JSON string.");
                        char esc = s[pos++];
                        switch (esc)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (pos + 4 > s.Length) throw new FormatException("Short \\u escape in JSON.");
                                sb.Append((char)int.Parse(s.Substring(pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                                pos += 4;
                                break;
                            default: throw new FormatException($"Invalid escape \\{esc} in JSON.");
                        }
                    }
                    else if (sb != null) sb.Append(c);
                }
                throw new FormatException("Unterminated JSON string.");
            }

            private double ReadNumber()
            {
                int start = pos;
                if (s[pos] == '-') pos++;
                while (pos < s.Length)
                {
                    char c = s[pos];
                    if ((c >= '0' && c <= '9') || c == '.' || c == 'e' || c == 'E' || c == '+' || c == '-') pos++;
                    else break;
                }
                return double.Parse(s.Substring(start, pos - start), CultureInfo.InvariantCulture);
            }

            private void Expect(string literal)
            {
                if (pos + literal.Length > s.Length || string.CompareOrdinal(s, pos, literal, 0, literal.Length) != 0)
                    throw new FormatException($"Expected '{literal}' at {pos}.");
                pos += literal.Length;
            }

            private void SkipWs()
            {
                while (pos < s.Length)
                {
                    char c = s[pos];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n') pos++;
                    else break;
                }
            }
        }
    }
}
