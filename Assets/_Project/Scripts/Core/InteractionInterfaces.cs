using UnityEngine;

namespace DeforestTheForest.Core
{
    public interface IInteractable
    {
        string InteractionPrompt { get; }
        bool CanInteract(GameObject interactor);
        void Interact(GameObject interactor);
    }

    public interface IHoldable : IInteractable
    {
        Transform HoldTransform { get; }
        Rigidbody Body { get; }
        float CarryWeight { get; }
        bool IsHeld { get; }
        void OnPickedUp(Transform holdAnchor);
        void OnDropped(Vector3 throwVelocity);
    }

    /// <summary>Interactable that can swallow the item the player is currently carrying (e.g. a log into a sawmill).</summary>
    public interface ICarryReceiver : IInteractable
    {
        string CarryPrompt { get; }
        bool CanAcceptCarried(ICarryHandler carrier);
        bool TryAcceptCarried(ICarryHandler carrier);
    }

    /// <summary>Interactable with a second action on the F key (e.g. machine power switch).</summary>
    public interface ISecondaryInteractable : IInteractable
    {
        bool CanSecondaryInteract(GameObject interactor);
        void SecondaryInteract(GameObject interactor);
    }

    public interface ICarryHandler
    {
        bool IsCarrying { get; }
        IHoldable HeldItem { get; }
        bool TryPickUp(IHoldable holdable);
    }

    public interface IChoppable
    {
        bool CanBeChopped { get; }
        string GetChopPrompt(int toolTier);
        void ApplyChopHit(ToolHitInfo hitInfo);
    }

    public interface IDebarkable
    {
        bool CanBeDebarked { get; }
        float DebarkProgress { get; }
        string DebarkPrompt { get; }
        void ApplyDebarkHit(ToolHitInfo hitInfo);
    }

    public interface ISellable
    {
        string DisplayName { get; }
        bool CanBeSold { get; }
        double GetSaleValue(float valueMultiplier);
        void OnSold();
    }
}
