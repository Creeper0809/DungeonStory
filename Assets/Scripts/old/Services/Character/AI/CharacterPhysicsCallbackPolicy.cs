using System;
using System.Collections.Generic;
using System.Reflection;
using BehaviorDesigner.Runtime;
using BehaviorDesigner.Runtime.Tasks;
using UnityEngine;

// The BT bridge owns this scene-local policy. Contacts and queries stay enabled;
// only unused notifications on the actor root are suppressed.
internal sealed class CharacterPhysicsCallbackPolicy
{
    private static readonly Dictionary<Type, bool> ComponentConsumers = new();
    private static readonly Dictionary<Type, bool> TaskConsumers = new();
    private Collider2D rootCollider;
    private LayerMask authoredMask;

    internal void Apply(BehaviorTree tree, Task root, bool usesDirectDecisionPipeline)
    {
        var current = tree.GetComponent<Collider2D>();
        if (current != rootCollider)
        {
            Restore();
            rootCollider = current;
            if (current != null) authoredMask = current.callbackLayers;
        }
        if (current == null) return;
        bool unknownActiveTree = root == null
            && (!usesDirectDecisionPipeline || tree.ExecutionStatus == TaskStatus.Running);
        bool required = !current.isTrigger || unknownActiveTree
            || current.attachedRigidbody != null && current.attachedRigidbody.gameObject != tree.gameObject
            || root != null && RequiresTaskCallbacks(root);
        if (!required)
        {
            foreach (var component in tree.GetComponents<MonoBehaviour>())
            {
                // The standard BT receiver forwards to its tasks, checked above.
                // A derived tree can own additional Unity callbacks of its own.
                if (component == tree && component.GetType() == typeof(BehaviorTree)) continue;
                if (component == null || HasCallbacks(component.GetType(), typeof(MonoBehaviour), ComponentConsumers))
                { required = true; break; }
            }
        }
        current.callbackLayers = required ? authoredMask : (LayerMask)0;
    }

    internal void Restore()
    {
        if (rootCollider != null) rootCollider.callbackLayers = authoredMask;
    }

    private static bool RequiresTaskCallbacks(Task task)
    {
        if (HasCallbacks(task.GetType(), typeof(Task), TaskConsumers)) return true;
        if (task is ParentTask parent && parent.Children != null)
            foreach (Task child in parent.Children)
                if (child == null || RequiresTaskCallbacks(child)) return true;
        return false;
    }

    private static bool HasCallbacks(Type type, Type defaultBase, Dictionary<Type, bool> consumers)
    {
        if (consumers.TryGetValue(type, out bool required)) return required;
        // Inspect implementations of known callback contracts, never invoke private APIs.
        for (Type current = type; current != null && current != defaultBase; current = current.BaseType)
            foreach (MethodInfo method in current.GetMethods(BindingFlags.Instance | BindingFlags.Public
                         | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                Type parameter;
                switch (method.Name)
                {
                    case "OnTriggerEnter2D": case "OnTriggerStay2D": case "OnTriggerExit2D":
                        parameter = typeof(Collider2D); break;
                    case "OnCollisionEnter2D": case "OnCollisionStay2D": case "OnCollisionExit2D":
                        parameter = typeof(Collision2D); break;
                    default: continue;
                }
                ParameterInfo[] arguments = method.GetParameters();
                if (arguments.Length == 1 && arguments[0].ParameterType == parameter)
                { consumers[type] = true; return true; }
            }
        consumers[type] = false;
        return false;
    }
}
