using UnityEngine;

namespace DeforestTheForest.TreesAndLogs
{
    /// <summary>
    /// A whole felled trunk that long-log machines (Skidder winch, Long-Log / Heavy-Log truck, Skycrane belly winch)
    /// can drag or carry without bucking it first.
    /// </summary>
    public interface ITrunkHaulable
    {
        Transform HaulTransform { get; }
        Rigidbody Body { get; }
        string SpeciesId { get; }
        int RemainingPieces { get; }
        float CurrentWeightKg { get; }
        float CurrentLengthMeters { get; }
        float DiameterMeters { get; }
        bool IsAttachedToVehicle { get; }
        bool CanBeHauled { get; }

        /// <summary>Hooks the trunk to a vehicle anchor. <paramref name="kinematicDrag"/>: true = rigidly carried (skycrane/truck bed), false = physics-driven winch drag.</summary>
        bool AttachToVehicle(Transform anchor, bool kinematicDrag);

        /// <summary>Releases the trunk back to physics with the given velocity.</summary>
        void DetachFromVehicle(Vector3 velocity);
    }

    /// <summary>Species-resolved data every freshly created <c>LogPiece</c> receives from a trunk, a harvester or the persistence layer.</summary>
    public struct WoodPieceData
    {
        public TreeDefinition Definition;
        public string SpeciesId;
        public float RadiusScale;
        public int WeightKg;
        public float LengthMeters;
        public float DiameterMeters;
        public float RadiusScale;
        public bool IsDebarked;
    }

    /// <summary>
    /// Implemented by <c>LogPiece</c> (Stream E integration) so trunks and the save system can hand over weight, size and
    /// debarked state without the piece having to guess them. Optional: pieces that do not implement it still spawn.
    /// </summary>
    public interface IWoodPieceInitializer
    {
        void ApplyWoodPieceData(in WoodPieceData data);
    }
}
