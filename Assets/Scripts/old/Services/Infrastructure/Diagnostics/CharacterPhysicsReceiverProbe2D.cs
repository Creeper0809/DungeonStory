#if UNITY_EDITOR
using UnityEngine;

public sealed class CharacterPhysicsReceiverProbe2D : MonoBehaviour
{
    public int EnterCount { get; private set; }
    public int StayCount { get; private set; }
    public int ExitCount { get; private set; }
    private void OnTriggerEnter2D(Collider2D other) => EnterCount++;
    private void OnTriggerStay2D(Collider2D other) => StayCount++;
    private void OnTriggerExit2D(Collider2D other) => ExitCount++;
}
#endif
