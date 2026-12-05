using UnityEngine;

namespace DeforestTheForest.Player
{
    /// <summary>
    /// Marks a PlayerBody instance as the Tripo ForestryWorker so runtime bootstrap
    /// does not treat it as the legacy Kenney hooded avatar.
    /// </summary>
    public sealed class ForestryWorkerMarker : MonoBehaviour
    {
    }
}
