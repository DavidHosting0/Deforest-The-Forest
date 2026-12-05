using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;

namespace DeForest.Factory
{
    /// <summary>
    /// Lets the player put logs on a placed belt: carried log with [E], or from the resource inventory.
    /// Belts that end at a machine input feed it automatically.
    /// </summary>
    public class FactoryBeltStation : MonoBehaviour, IInteractable, ICarryReceiver
    {
        private FactoryManager _manager;
        private ConveyorLine _belt;

        public void Bind(FactoryManager manager, ConveyorLine belt)
        {
            _manager = manager;
            _belt = belt;
        }

        public string InteractionPrompt
        {
            get
            {
                if (_belt == null || _manager == null)
                {
                    return string.Empty;
                }

                int logs = _manager.GetInventoryItemCount(FactoryItemType.RawLog);
                if (logs > 0)
                {
                    return $"[E] Put log  ·  Belt  ·  {logs} in inventory";
                }

                return _belt.ItemCount >= _belt.MaxItems
                    ? "Belt is full"
                    : "[E] Put log  ·  Belt";
            }
        }

        public string CarryPrompt => "[E] Put log  ·  Belt";

        public bool CanInteract(GameObject interactor) => _belt != null && _manager != null;

        public void Interact(GameObject interactor)
        {
            if (_belt == null || _manager == null)
            {
                return;
            }

            if (!_manager.TryFeedBeltFromInventory(_belt, FactoryItemType.RawLog))
            {
                _manager.TryFeedBeltFromInventory(_belt, FactoryItemType.DebarkedLog);
            }
        }

        public bool CanAcceptCarried(ICarryHandler carrier)
        {
            return _belt != null &&
                   carrier != null &&
                   carrier.HeldItem is LogPiece log &&
                   !log.IsSold &&
                   _belt.CanAccept(FactoryMachineStation.ItemTypeOf(log));
        }

        public bool TryAcceptCarried(ICarryHandler carrier)
        {
            if (!CanAcceptCarried(carrier))
            {
                return false;
            }

            LogPiece log = (LogPiece)carrier.HeldItem;
            if (!_belt.TryEnqueue(FactoryMachineStation.ItemTypeOf(log)))
            {
                return false;
            }

            if (carrier is PlayerCarryController carry)
            {
                carry.DropHeldItem(false);
            }

            FactoryMachineStation.DisposeLog(log);
            return true;
        }
    }
}
