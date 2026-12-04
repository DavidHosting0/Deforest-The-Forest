using System;
using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Machines;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.Player
{
    public class PlayerCarryController : MonoBehaviour, ICarryHandler
    {
        [Header("References")]
        [Tooltip("Child transform in front of the camera where held logs attach.")]
        [SerializeField] private Transform holdAnchor;
        [SerializeField] private Transform cameraTransform;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private FirstPersonToolRig toolRig;
        [SerializeField] private UpgradeManager upgradeManager;

        [Header("Drop & Throw")]
        [SerializeField] private float baseDropForce = 1.5f;
        [SerializeField] private float baseThrowForce = 7.5f;
        [SerializeField] private float upwardDropLift = 0.8f;

        [Header("Audio")]
        [SerializeField] private AudioEventChannel audioChannel;
        [SerializeField] private AudioCueDefinition pickupCue;
        [SerializeField] private AudioCueDefinition dropCue;

        private IHoldable _heldItem;

        public bool IsCarrying => IsHeldItemValid();
        public IHoldable HeldItem => IsHeldItemValid() ? _heldItem : null;

        public event Action<IHoldable> OnItemPickedUp;
        public event Action<IHoldable> OnItemDropped;

        private void Awake()
        {
            if (playerController == null)
            {
                playerController = GetComponent<FirstPersonController>();
            }
        }

        private void Update()
        {
            if (_heldItem != null && !IsHeldItemValid())
            {
                ClearDestroyedHeldReference();
            }
        }

        public bool TryPickUp(IHoldable holdable)
        {
            if (holdable == null || IsCarrying || holdable.IsHeld)
            {
                return false;
            }

            if (holdable is LogPiece piece && !piece.IsHandCarryable)
            {
                piece.NotifyTooHeavy();
                return false;
            }

            _heldItem = holdable;
            _heldItem.OnPickedUp(holdAnchor);

            if (playerController != null && (VehicleAgent.ActiveTow == null || !VehicleAgent.ActiveTow.IsTowing))
            {
                float weightKg = holdable is LogPiece logPiece ? logPiece.WeightKg : holdable.CarryWeight;
                playerController.SetExternalSpeedMultiplier(WoodEconomyConstants.GetCarrySpeedFactor(weightKg));
            }

            if (toolRig != null)
            {
                toolRig.SetHidden(true);
            }

            if (audioChannel != null && pickupCue != null)
            {
                audioChannel.RaisePlayAtPoint(pickupCue, holdAnchor != null ? holdAnchor.position : transform.position);
            }

            OnItemPickedUp?.Invoke(_heldItem);
            return true;
        }

        public void DropHeldItem(bool applyThrowForce)
        {
            if (!IsCarrying)
            {
                return;
            }

            IHoldable dropped = _heldItem;
            _heldItem = null;

            Vector3 forward = cameraTransform != null ? cameraTransform.forward : transform.forward;
            float throwMult = upgradeManager != null ? upgradeManager.CurrentStats.CarryThrowForceMultiplier : 1f;
            float weightFactor = 1f / Mathf.Max(0.5f, dropped.CarryWeight);
            float force = (applyThrowForce ? baseThrowForce * throwMult : baseDropForce) * weightFactor;
            Vector3 velocity = forward * force + Vector3.up * upwardDropLift;

            dropped.OnDropped(velocity);

            if (playerController != null && (VehicleAgent.ActiveTow == null || !VehicleAgent.ActiveTow.IsTowing))
            {
                playerController.SetExternalSpeedMultiplier(1f);
            }

            if (toolRig != null)
            {
                toolRig.SetHidden(false);
            }

            if (audioChannel != null && dropCue != null)
            {
                audioChannel.RaisePlayAtPoint(dropCue, transform.position);
            }

            OnItemDropped?.Invoke(dropped);
        }

        private bool IsHeldItemValid()
        {
            if (_heldItem == null)
            {
                return false;
            }

            UnityEngine.Object unityObj = _heldItem as UnityEngine.Object;
            return unityObj != null;
        }

        private void ClearDestroyedHeldReference()
        {
            IHoldable previous = _heldItem;
            _heldItem = null;

            if (playerController != null && (VehicleAgent.ActiveTow == null || !VehicleAgent.ActiveTow.IsTowing))
            {
                playerController.SetExternalSpeedMultiplier(1f);
            }

            if (toolRig != null)
            {
                toolRig.SetHidden(false);
            }

            OnItemDropped?.Invoke(previous);
        }
    }
}
