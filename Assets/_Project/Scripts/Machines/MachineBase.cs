using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;

namespace DeforestTheForest.Machines
{
    public abstract class MachineBase : MonoBehaviour, IMachine, IInteractable
    {
        [Header("Machine Configuration")]
        [SerializeField] protected MachineDefinition machineDefinition;
        [SerializeField] protected UpgradeManager upgradeManager;
        [SerializeField] protected AudioEventChannel audioChannel;
        [SerializeField] protected bool startPowered = true;

        protected bool _isPowered;
        protected float _cycleTimer;

        public MachineDefinition Definition => machineDefinition;
        public bool IsPowered => _isPowered;
        public abstract bool IsRunning { get; }

        public float CycleProgress
        {
            get
            {
                float duration = GetEffectiveCycleSeconds();
                return duration > 0f ? Mathf.Clamp01(_cycleTimer / duration) : 0f;
            }
        }

        public virtual string InteractionPrompt
        {
            get
            {
                string label = machineDefinition != null ? machineDefinition.DisplayName : name;
                return _isPowered ? $"[E] Turn off  ·  {label}" : $"[E] Turn on  ·  {label}";
            }
        }

        protected virtual void Awake()
        {
            _isPowered = startPowered;
        }

        protected virtual void Update()
        {
            if (!_isPowered || !IsRunning)
            {
                return;
            }

            _cycleTimer += Time.deltaTime;
            float duration = GetEffectiveCycleSeconds();

            if (_cycleTimer >= duration)
            {
                _cycleTimer = 0f;
                OnCycleCompleted();

                if (audioChannel != null && machineDefinition != null && machineDefinition.CycleCompleteCue != null)
                {
                    audioChannel.RaisePlayAtPoint(machineDefinition.CycleCompleteCue, transform.position);
                }
            }
        }

        public virtual void SetPowered(bool powered)
        {
            _isPowered = powered;
        }

        public virtual bool CanInteract(GameObject interactor)
        {
            return true;
        }

        public virtual void Interact(GameObject interactor)
        {
            SetPowered(!_isPowered);
        }

        public abstract bool TryAcceptInput(GameObject item);
        protected abstract void OnCycleCompleted();

        protected virtual float GetEffectiveCycleSeconds()
        {
            float baseSeconds = machineDefinition != null ? machineDefinition.BaseCycleSeconds : 3f;
            float speedMult = upgradeManager != null ? upgradeManager.CurrentStats.MachineSpeedMultiplier : 1f;
            return baseSeconds / Mathf.Max(0.1f, speedMult);
        }
    }
}
