#if UNITY_EDITOR
using System;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public static class CharacterPhysicsCallbackPolicyDebugScenarios
{
    public static void VerifyForBatch()
    {
        var scene = SceneManager.CreateScene("CharacterPhysicsCallbackPolicyFixture",
            new CreateSceneParameters(LocalPhysicsMode.Physics2D));
        GameObject actor = null, peer = null;
        try
        {
            actor = new GameObject("CallbackPolicyActor");
            actor.SetActive(false);
            SceneManager.MoveGameObjectToScene(actor, scene);
            var body = actor.AddComponent<Rigidbody2D>();
            body.gravityScale = 0f;
            var collider = actor.AddComponent<BoxCollider2D>();
            collider.isTrigger = true;
            LayerMask authored = (1 << 0) | (1 << 5);
            collider.callbackLayers = authored;
            var tree = actor.AddComponent<BehaviorTree>();
            tree.StartWhenEnabled = false;
            tree.DungeonStoryEnsureBehaviorSourceOwnership();
            tree.GetBehaviorSource().RootTask = new Sequence();
            tree.DungeonStoryConfigurePhysicsCallbacks();
            Require(collider.callbackLayers.value == 0, "Unused actor callbacks were not suppressed.");
            Require(collider.contactCaptureLayers.value == -1, "Contact capture was changed.");

            tree.GetBehaviorSource().RootTask = new HasEnteredTrigger2D();
            tree.DungeonStoryConfigurePhysicsCallbacks();
            Require(collider.callbackLayers.value == authored.value, "Stock BT contact consumer lost its authored mask.");
            tree.GetBehaviorSource().RootTask = new Sequence();
            tree.DungeonStoryConfigurePhysicsCallbacks();
            Require(collider.callbackLayers.value == 0, "Non-contact graph did not restore suppression.");
            tree.DungeonStoryReloadExternalBehaviorForRuntime();
            Require(collider.callbackLayers.value == authored.value, "Graph reload did not restore the authored mask.");
            tree.DungeonStoryConfigurePhysicsCallbacks();
            Require(collider.callbackLayers.value == authored.value, "An unloaded graph lost its callbacks.");
            tree.DungeonStoryEnsurePhysicsCallbacks(true);
            Require(collider.callbackLayers.value == 0, "Inactive unloaded tree retained direct-pipeline callbacks.");
            tree.DungeonStoryEnsurePhysicsCallbacks(false);
            Require(collider.callbackLayers.value == authored.value, "Leaving the direct pipeline lost the original mask.");
            tree.GetBehaviorSource().RootTask = new Sequence();
            tree.DungeonStoryConfigurePhysicsCallbacks();

            peer = new GameObject("CallbackPolicyDoorSide");
            peer.SetActive(false);
            SceneManager.MoveGameObjectToScene(peer, scene);
            var peerCollider = peer.AddComponent<BoxCollider2D>();
            peerCollider.isTrigger = true;
            var peerProbe = peer.AddComponent<CharacterPhysicsReceiverProbe2D>();
            int peerMask = peerCollider.callbackLayers.value;
            actor.SetActive(true);
            peer.SetActive(true);
            Physics2D.SyncTransforms();
            var physics = scene.GetPhysicsScene2D();
            Require(physics.Simulate(.02f) && physics.Simulate(.02f), "Local trigger simulation did not run.");
            Require(collider.IsTouching(peerCollider) && peerProbe.EnterCount > 0 && peerProbe.StayCount > 0,
                "Suppression removed contacts or the other collider's enter/stay callbacks.");
            body.position = new Vector2(4f, 0f);
            Require(physics.Simulate(.02f) && peerProbe.ExitCount > 0, "Other-side exit callback was lost.");
            Require(peerCollider.callbackLayers.value == peerMask, "Other-side callback mask changed.");

            var actorProbe = actor.AddComponent<CharacterPhysicsReceiverProbe2D>();
            tree.DungeonStoryConfigurePhysicsCallbacks();
            Require(collider.callbackLayers.value == authored.value, "A real component callback consumer lost its mask.");
            body.position = Vector2.zero;
            Require(physics.Simulate(.02f) && physics.Simulate(.02f)
                && actorProbe.EnterCount > 0 && actorProbe.StayCount > 0, "Component enter/stay callbacks were not delivered.");
            body.position = new Vector2(4f, 0f);
            Require(physics.Simulate(.02f) && actorProbe.ExitCount > 0, "Component exit callback was not delivered.");
            Debug.Log("CHARACTER_PHYSICS_CALLBACK_POLICY_PASS; stockBtMask=true; authoredMaskRestored=true; contactQuery=true; otherSideEnterStayExit=true; componentEnterStayExit=true");
        }
        finally
        {
            if (actor != null) Object.DestroyImmediate(actor);
            if (peer != null) Object.DestroyImmediate(peer);
            SceneManager.UnloadSceneAsync(scene);
        }
    }

    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
#endif
