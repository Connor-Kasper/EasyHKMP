using UnityEngine;

namespace Hkmp.Fsm;

/// <summary>
/// MonoBehaviour that destroys its GameObject as soon as a target GameObject is destroyed. It does what the
/// "destroy_if_gameobject_null" FSM of a part that was taken out of an enemy does in the game, for the parts of the copy
/// of the enemy, where that FSM cannot find the enemy any more.
/// </summary>
internal class DestroyWithObject : MonoBehaviour {
    /// <summary>
    /// The GameObject whose destruction also destroys this GameObject.
    /// </summary>
    public GameObject Target { get; set; }

    public void Update() {
        if (Target == null) {
            Destroy(gameObject);
        }
    }
}
