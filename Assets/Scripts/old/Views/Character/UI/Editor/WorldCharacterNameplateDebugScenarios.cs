using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.Foundation;
using TMPro;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class WorldCharacterNameplateDebugScenarios
{
    [MenuItem("DungeonStory/Debug/Character/Run World Nameplate Scenarios")]
    public static void RunFromMenu()
    {
        bool success = RunAll(logSuccess: true);
        if (!success)
        {
            Debug.LogError("World character nameplate scenarios failed.");
        }
    }

    public static bool RunAll(bool logSuccess)
    {
        string report = RunHealthOverlayScenario();
        bool success = report.StartsWith("PASS", StringComparison.Ordinal);
        if (success)
        {
            if (logSuccess)
            {
                Debug.Log($"WORLD_NAMEPLATE_VALIDATION={report}");
            }

            return true;
        }

        Debug.LogError($"WORLD_NAMEPLATE_VALIDATION={report}");
        return false;
    }

    private static string RunHealthOverlayScenario()
    {
        GameObject actorObject = null;
        try
        {
            actorObject = CreateActorObject();
            CharacterActor actor = actorObject.GetComponent<CharacterActor>();
            actor.EnsureRuntimeState();
            CharacterAiEditorTestDependencies.Inject(actorObject);
            CharacterSO definition = CharacterAiEditorTestDependencies.ContentDefinitions
                .GetAll<CharacterSO>().First(value => value.role != CharacterRole.Owner);
            actor.Identity.SetData(definition, CharacterRuntimeProfileFactory.CreateEditorSnapshot(definition));
            actor.Identity.SetPersistentId("character:qa:world-nameplate");
            actor.SetLifecycleState(CharacterLifecycleState.Active);
            actor.InitializeStats(resetCurrentHealth: true);

            WorldCharacterNameplate nameplate = WorldCharacterNameplate.Ensure(actor);
            nameplate.RefreshNowForDebug();

            Transform root = actorObject.transform.Find("WorldNameplate");
            TextMeshPro text = root != null ? root.GetComponentInChildren<TextMeshPro>(true) : null;
            LineRenderer[] lines = root != null
                ? root.GetComponentsInChildren<LineRenderer>(true)
                : Array.Empty<LineRenderer>();
            LineRenderer background = lines.FirstOrDefault(line => line.name == "HealthBackground");
            LineRenderer fill = lines.FirstOrDefault(line => line.name == "HealthFill");
            MeshRenderer textRenderer = text != null ? text.GetComponent<MeshRenderer>() : null;
            SpriteRenderer spriteRenderer = actor.VisualRenderer;
            bool fullHealthHidden = fill != null
                && background != null
                && !fill.gameObject.activeInHierarchy
                && !background.gameObject.activeInHierarchy;

            actor.ApplyDamage(actor.MaxHealth * 0.5f, "nameplate validation");
            nameplate.RefreshNowForDebug();
            float damagedRight = fill != null ? fill.GetPosition(1).x : float.NaN;
            float backgroundRight = background != null ? background.GetPosition(1).x : float.NaN;
            bool damagedHealthVisible = fill != null
                && background != null
                && fill.gameObject.activeInHierarchy
                && background.gameObject.activeInHierarchy
                && damagedRight < backgroundRight;

            bool valid = root != null
                && text != null
                && fill != null
                && lines.Length >= 2
                && !string.IsNullOrWhiteSpace(text.text)
                && text.fontSize >= 2f
                && fullHealthHidden
                && damagedHealthVisible
                && textRenderer != null
                && spriteRenderer != null
                && textRenderer.sortingLayerName == "UI"
                && SortingLayer.GetLayerValueFromID(textRenderer.sortingLayerID)
                    > SortingLayer.GetLayerValueFromID(spriteRenderer.sortingLayerID)
                && textRenderer.sortingOrder > spriteRenderer.sortingOrder;

            Require(valid, "Initial health, damage, label and sorting");
            CharacterVitalsSnapshot damaged = actor.Stats.GetVitalsProjection();
            Require(damaged.CurrentHealth == actor.CurrentHealth && damaged.MaximumHealth == actor.MaxHealth
                && damaged.IsDead == actor.IsDead, "Single read must match authoritative scalar values");
            actor.Heal(actor.MaxHealth);
            nameplate.RefreshNowForDebug();
            Require(!fill.gameObject.activeInHierarchy, "Healing must hide the bar immediately");
            nameplate.SetCombatActive(true);
            nameplate.RefreshNowForDebug();
            Require(fill.gameObject.activeInHierarchy, "Combat must reveal a full health bar immediately");
            nameplate.SetCommandSelected(true);
            Require(text.color == new Color(0.35f, 1f, 0.72f, 1f), "Selection color must update immediately");
            VerifyGeometry(actor, nameplate, root);
            actor.SetLifecycleState(CharacterLifecycleState.OnExpedition);
            nameplate.RefreshNowForDebug();
            Require(!root.gameObject.activeSelf, "Expedition must hide the label");
            actor.SetLifecycleState(CharacterLifecycleState.Active);
            nameplate.RefreshNowForDebug();
            Require(root.gameObject.activeSelf, "Returning must restore the label immediately");

            return valid
                ? $"PASS; text={text.text}; font={text.fontSize:0.###}; fullHidden={fullHealthHidden}; damagedRight={damagedRight:0.###}; backgroundRight={backgroundRight:0.###}; sorting={textRenderer.sortingLayerName}:{textRenderer.sortingOrder}; heal/combat/selection/geometry/clamp/lifecycle=true"
                : $"FAIL; root={root != null}; text={text != null}; fill={fill != null}; lines={lines.Length}; font={(text != null ? text.fontSize : 0f):0.###}; fullHidden={fullHealthHidden}; damagedVisible={damagedHealthVisible}; damagedRight={damagedRight:0.###}; backgroundRight={backgroundRight:0.###}; sorting={textRenderer?.sortingLayerName}:{textRenderer?.sortingOrder}";
        }
        catch (Exception ex)
        {
            Debug.LogException(ex);
            return $"FAIL; exception={ex.GetType().Name}; message={ex.Message}";
        }
        finally
        {
            if (actorObject != null)
            {
                Object.DestroyImmediate(actorObject);
            }
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Nameplate: " + message);
    }

    private static void VerifyGeometry(CharacterActor actor, WorldCharacterNameplate plate, Transform root)
    {
        var cameraObject = new GameObject("Nameplate geometry camera");
        try
        {
            var camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.transform.position = new Vector3(0f, 0f, -10f);
            plate.Bind(actor, new FixedCameraProvider(camera));
            var warning = root.Find("DeprivationWarning").GetComponent<TextMeshPro>();
            var update = typeof(WorldCharacterNameplate).GetMethod("UpdatePosition",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            foreach (float scale in new[] { 0.75f, 1.6f })
            foreach (float x in new[] { -9f, 0f, 9f })
            {
                actor.transform.localScale = new Vector3(scale, scale * 1.2f, 1f);
                actor.transform.position = new Vector3(x, 1f, 0f);
                plate.RefreshNowForDebug();
                Bounds bounds = actor.VisualRenderer.bounds;
                float bottom = actor.transform.InverseTransformPoint(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z)).y;
                Require(Vector3.Distance(root.localPosition, new Vector3(0f, bottom - 0.18f, 0f)) < 0.0001f,
                    "Scaled and translated sprite feet must retain the nameplate offset");
                warning.text = "붕괴 위험";
                warning.gameObject.SetActive(true);
                Vector3 expected = new Vector3(0f,
                    Mathf.Max(0.6f, bounds.size.y / Mathf.Max(0.01f, actor.transform.lossyScale.y)) + 0.18f * 2.2f, 0f);
                float pixels = Screen.height / Mathf.Max(0.01f, camera.orthographicSize * 2f);
                float halfWidth = Mathf.Max(0.5f, warning.preferredWidth * warning.transform.lossyScale.x) * pixels * 0.5f;
                float minimum = 8f + halfWidth, maximum = Screen.width - 8f - halfWidth;
                if (maximum > minimum)
                {
                    float screenX = camera.WorldToScreenPoint(root.TransformPoint(expected)).x;
                    expected.x += (Mathf.Clamp(screenX, minimum, maximum) - screenX) / pixels
                        / Mathf.Max(0.01f, Mathf.Abs(root.lossyScale.x));
                }
                update.Invoke(plate, new object[] { true });
                Require(Vector3.Distance(warning.transform.localPosition, expected) < 0.0001f,
                    "Final warning position must match the existing screen clamp");
                Vector3 first = warning.transform.localPosition;
                update.Invoke(plate, new object[] { true });
                Require(warning.transform.localPosition.Equals(first), "Repeated refresh must not accumulate clamp offsets");
            }
        }
        finally
        {
            plate.Bind(actor);
            Object.DestroyImmediate(cameraObject);
        }
    }

    private sealed class FixedCameraProvider : IMainCameraProvider
    {
        public FixedCameraProvider(Camera camera) { Camera = camera; }
        public Camera Camera { get; }
        public bool TryGetCamera(out Camera camera) { camera = Camera; return camera != null; }
    }

    private static GameObject CreateActorObject()
    {
        GameObject actorObject = new GameObject("World Nameplate Scenario Actor");
        SpriteRenderer spriteRenderer = actorObject.AddComponent<SpriteRenderer>();
        spriteRenderer.sprite = CreateOnePixelSprite();
        spriteRenderer.sortingLayerName = "Default";
        spriteRenderer.sortingOrder = 120;
        actorObject.AddComponent<CharacterActor>();
        return actorObject;
    }

    private static Sprite CreateOnePixelSprite()
    {
        Texture2D texture = new Texture2D(1, 1, TextureFormat.RGBA32, mipChain: false)
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        texture.SetPixel(0, 0, Color.white);
        texture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0f), 1f);
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }

    private sealed class NoopStaffDiscontentRuntimeService : IStaffDiscontentRuntimeService
    {
        public float GetWorkEfficiencyMultiplier(CharacterActor staff) => 1f;

        public bool ShouldBlockWork(CharacterActor staff, out string reason)
        {
            reason = string.Empty;
            return false;
        }

        public bool IsRebellionTarget(CharacterActor target) => false;

        public bool ResolveSuppressedRebel(CharacterActor rebel, CharacterActor defender) => false;
    }

    private sealed class NoopOwnerRunLifecycleService : IOwnerRunLifecycleService
    {
        public void HandleOwnerDeath(CharacterActor owner, string reason)
        {
        }
    }

    private sealed class NeutralMetaProgressionRuntimeReader : IMetaProgressionRuntimeReader
    {
        public int GetStartingFacilityCandidateBonus() => 0;
        public int GetStartingOwnerTraitCandidateBonus() => 0;
        public float GetOwnerMaxHealthMultiplier() => 1f;
        public float GetInvasionWarningThresholdMultiplier() => 1f;
        public float GetCommerceStockCostMultiplier(StockCategory category) => 1f;
        public float GetFortressFacilityCostMultiplier(BuildingSO building) => 1f;
        public float GetArcaneResearchWorkMultiplier() => 1f;
        public bool IsRecipePreserved(string recipeId) => false;

        public IReadOnlyCollection<int> GetExpandedBasicPurchaseBuildingIds(
            IEnumerable<BuildingSO> buildings)
        {
            return Array.Empty<int>();
        }
    }
}
