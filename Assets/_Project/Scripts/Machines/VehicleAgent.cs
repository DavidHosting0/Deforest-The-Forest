using System;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.Machines
{
    /// <summary>Vehicle work-loop states for the depot hauling cycle.</summary>
    public enum VehicleWorkState
    {
        Seeking = 0,
        Working = 1,
        ReturningToDepot = 2,
        Unloading = 3,
        PlayerDriven = 4
    }

    /// <summary>
    /// Logging vehicle brain. Player-driven carts (Hand Cart) support attach/tow, cargo load/unload, and sell-zone dump.
    /// Later vehicles keep the Seeking → Working → ReturningToDepot → Unloading stub loop.
    /// </summary>
    public class VehicleAgent : MonoBehaviour, IInteractable
    {
        [Header("Definition")]
        [Tooltip("ScriptableObject that drives work/unload durations and cargo capacity.")]
        [SerializeField] private VehicleDefinition definition;

        [Header("Runtime")]
        [Tooltip("Starting state when the agent enables.")]
        [SerializeField] private VehicleWorkState initialState = VehicleWorkState.Seeking;

        [Header("Player Tow")]
        [SerializeField] private Vector3 hitchOffset = new Vector3(0f, 0f, -1.55f);
        [SerializeField] private float towFollowLerp = 14f;
        [SerializeField] private float towYawLerp = 10f;
        [SerializeField] private float loadedMoveSpeedMultiplier = 0.82f;

        [Header("Cargo")]
        [SerializeField] private Transform cargoAnchor;
        [SerializeField] private Vector3 cargoSlotSpacing = new Vector3(0f, 0.28f, 0.55f);

        [Header("Audio")]
        [SerializeField] private AudioEventChannel audioChannel;
        [SerializeField] private AudioCueDefinition attachCue;
        [SerializeField] private AudioCueDefinition loadCue;
        [SerializeField] private AudioCueDefinition unloadCue;

        private static VehicleAgent _activeTow;

        private readonly List<LogPiece> _cargo = new List<LogPiece>(8);
        private VehicleWorkState _state;
        private float _stateTimer;
        private int _cargoCount;
        private Transform _towTarget;
        private FirstPersonController _towController;
        private PlayerCarryController _towCarry;
        private bool _physicsReady;

        public static VehicleAgent ActiveTow => _activeTow;

        public VehicleDefinition Definition => definition;
        public VehicleWorkState State => _state;
        public int CargoCount => _cargo.Count;
        public int CargoCapacity => definition != null ? Mathf.Max(1, definition.CargoCapacity) : 2;
        public bool IsPlayerDriven => definition != null && definition.IsPlayerDriven;
        public bool IsTowing => _towTarget != null;
        public bool HasCargoSpace => _cargo.Count < CargoCapacity;
        public bool HasCargo => _cargo.Count > 0;

        public string InteractionPrompt
        {
            get
            {
                if (IsTowing)
                {
                    if (HasCargo)
                    {
                        return $"[E] Release cart  |  [F] Take log ({_cargo.Count}/{CargoCapacity})";
                    }

                    return "[E] Release cart";
                }

                if (HasCargo)
                {
                    return $"[E] Pull cart  |  [F] Take log ({_cargo.Count}/{CargoCapacity})";
                }

                return "[E] Pull cart";
            }
        }

        public event Action<VehicleWorkState, VehicleWorkState> OnStateChanged;
        public event Action<int> OnCargoChanged;

        private void Awake()
        {
            EnsurePhysicsSetup();
            EnsureCargoAnchor();
        }

        private void OnEnable()
        {
            if (IsPlayerDriven)
            {
                SetState(VehicleWorkState.PlayerDriven, force: true);
            }
            else
            {
                SetState(initialState, force: true);
            }
        }

        private void OnDisable()
        {
            if (IsTowing)
            {
                DetachFromPlayer(restoreSpeed: true);
            }
        }

        private void Update()
        {
            if (definition == null)
            {
                return;
            }

            if (_state == VehicleWorkState.PlayerDriven || IsPlayerDriven)
            {
                return;
            }

            switch (_state)
            {
                case VehicleWorkState.Seeking:
                    SetState(VehicleWorkState.Working);
                    break;

                case VehicleWorkState.Working:
                    _stateTimer -= Time.deltaTime;
                    if (_stateTimer <= 0f)
                    {
                        _cargoCount = definition.CargoCapacity;
                        SetState(VehicleWorkState.ReturningToDepot);
                    }
                    break;

                case VehicleWorkState.ReturningToDepot:
                    SetState(VehicleWorkState.Unloading);
                    break;

                case VehicleWorkState.Unloading:
                    _stateTimer -= Time.deltaTime;
                    if (_stateTimer <= 0f)
                    {
                        _cargoCount = 0;
                        SetState(VehicleWorkState.Seeking);
                    }
                    break;
            }
        }

        private void LateUpdate()
        {
            if (!IsTowing || _towTarget == null)
            {
                return;
            }

            Vector3 desired = _towTarget.TransformPoint(hitchOffset);
            transform.position = Vector3.Lerp(transform.position, desired, 1f - Mathf.Exp(-towFollowLerp * Time.deltaTime));

            Vector3 flatForward = _towTarget.forward;
            flatForward.y = 0f;
            if (flatForward.sqrMagnitude > 0.001f)
            {
                Quaternion targetRot = Quaternion.LookRotation(flatForward.normalized, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, 1f - Mathf.Exp(-towYawLerp * Time.deltaTime));
            }

            RefreshCargoLayout();
        }

        private void OnTriggerStay(Collider other)
        {
            if (!IsPlayerDriven || !HasCargo)
            {
                return;
            }

            SellZone sellZone = other.GetComponentInParent<SellZone>();
            if (sellZone != null)
            {
                DumpCargoIntoWorld();
            }
        }

        public void SetDefinition(VehicleDefinition vehicleDefinition)
        {
            definition = vehicleDefinition;
            if (IsPlayerDriven && isActiveAndEnabled)
            {
                SetState(VehicleWorkState.PlayerDriven, force: true);
            }

            EnsurePhysicsSetup();
            EnsureCargoAnchor();
        }

        public bool CanInteract(GameObject interactor)
        {
            if (!IsPlayerDriven || interactor == null)
            {
                return false;
            }

            // While towing, still allow interact for release / load.
            return true;
        }

        public void Interact(GameObject interactor)
        {
            if (!IsPlayerDriven || interactor == null)
            {
                return;
            }

            PlayerCarryController carry = interactor.GetComponentInParent<PlayerCarryController>();
            if (carry != null && carry.IsCarrying && carry.HeldItem is LogPiece)
            {
                TryLoadFromCarrier(carry);
                return;
            }

            FirstPersonController controller = interactor.GetComponentInParent<FirstPersonController>();
            if (IsTowing && controller != null && ReferenceEquals(_towController, controller))
            {
                DetachFromPlayer(restoreSpeed: true);
                return;
            }

            TryAttachToPlayer(interactor);
        }

        public bool TryLoadFromCarrier(PlayerCarryController carry)
        {
            if (carry == null || !carry.IsCarrying || !(carry.HeldItem is LogPiece log) || !HasCargoSpace)
            {
                return false;
            }

            // Drop without throw so we can re-parent into cargo.
            carry.DropHeldItem(false);
            if (log == null || log.IsSold || log.IsHeld)
            {
                return false;
            }

            AdoptLog(log);
            PlayCue(loadCue);
            return true;
        }

        public bool TryUnloadToCarrier(PlayerCarryController carry)
        {
            if (carry == null || carry.IsCarrying || !HasCargo)
            {
                return false;
            }

            LogPiece log = _cargo[_cargo.Count - 1];
            _cargo.RemoveAt(_cargo.Count - 1);
            _cargoCount = _cargo.Count;
            OnCargoChanged?.Invoke(_cargo.Count);

            Vector3 handoff = transform.position + transform.right * 0.65f + Vector3.up * 0.55f;
            ReleaseLogToWorld(log, handoff, Vector3.zero);
            bool picked = carry.TryPickUp(log);
            if (!picked && log != null && !log.IsSold)
            {
                ReleaseLogToWorld(log, transform.position + transform.right * 0.75f + Vector3.up * 0.25f, Vector3.up * 0.4f);
            }

            PlayCue(unloadCue);
            ApplyTowSpeedModifier();
            return picked;
        }

        public bool CanAcceptLogFrom(PlayerCarryController carry)
        {
            return IsPlayerDriven && HasCargoSpace && carry != null && carry.IsCarrying && carry.HeldItem is LogPiece;
        }

        private void TryAttachToPlayer(GameObject interactor)
        {
            FirstPersonController controller = interactor.GetComponentInParent<FirstPersonController>();
            Transform root = controller != null ? controller.transform : interactor.transform;
            if (root == null)
            {
                return;
            }

            if (IsTowing && _towTarget == root)
            {
                return;
            }

            if (IsTowing)
            {
                DetachFromPlayer(restoreSpeed: true);
            }

            _towTarget = root;
            _towController = controller;
            _towCarry = interactor.GetComponentInParent<PlayerCarryController>();
            _activeTow = this;
            ApplyTowSpeedModifier();
            SetState(VehicleWorkState.PlayerDriven, force: true);
            PlayCue(attachCue);
        }

        private void DetachFromPlayer(bool restoreSpeed)
        {
            if (restoreSpeed && _towController != null)
            {
                _towController.SetExternalSpeedMultiplier(1f);
            }

            if (ReferenceEquals(_activeTow, this))
            {
                _activeTow = null;
            }

            _towTarget = null;
            _towController = null;
            _towCarry = null;
        }

        private void ApplyTowSpeedModifier()
        {
            if (_towController == null)
            {
                return;
            }

            float mult = HasCargo ? loadedMoveSpeedMultiplier : 0.92f;
            _towController.SetExternalSpeedMultiplier(mult);
        }

        private void AdoptLog(LogPiece log)
        {
            if (log == null)
            {
                return;
            }

            // Force held-style kinematic parenting without going through carry.
            if (log.IsHeld)
            {
                log.OnDropped(Vector3.zero);
            }

            Rigidbody body = log.Body;
            if (body != null)
            {
                body.isKinematic = true;
            }

            Collider[] cols = log.GetComponentsInChildren<Collider>();
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null)
                {
                    cols[i].enabled = false;
                }
            }

            log.transform.SetParent(cargoAnchor != null ? cargoAnchor : transform, true);
            _cargo.Add(log);
            _cargoCount = _cargo.Count;
            OnCargoChanged?.Invoke(_cargo.Count);
            RefreshCargoLayout();
            ApplyTowSpeedModifier();
        }

        private void DumpCargoIntoWorld()
        {
            if (_cargo.Count == 0)
            {
                return;
            }

            // Copy first — Release mutates the list.
            LogPiece[] dump = _cargo.ToArray();
            _cargo.Clear();
            _cargoCount = 0;
            OnCargoChanged?.Invoke(0);

            for (int i = 0; i < dump.Length; i++)
            {
                LogPiece log = dump[i];
                if (log == null)
                {
                    continue;
                }

                Vector3 dropPos = transform.position + transform.forward * 0.4f + Vector3.up * (0.35f + i * 0.15f) +
                                  transform.right * ((i % 2 == 0 ? -0.25f : 0.25f));
                ReleaseLogToWorld(log, dropPos, Vector3.zero);
            }

            PlayCue(unloadCue);
            ApplyTowSpeedModifier();
        }

        private void ReleaseLogToWorld(LogPiece log, Vector3 worldPos, Vector3 velocity)
        {
            if (log == null)
            {
                return;
            }

            log.transform.SetParent(null, true);
            log.transform.position = worldPos;

            Collider[] cols = log.GetComponentsInChildren<Collider>();
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null)
                {
                    cols[i].enabled = true;
                }
            }

            Rigidbody body = log.Body;
            if (body != null)
            {
                body.isKinematic = false;
#if UNITY_6000_0_OR_NEWER
                body.linearVelocity = velocity;
#else
                body.velocity = velocity;
#endif
            }
        }

        private void RefreshCargoLayout()
        {
            Transform anchor = cargoAnchor != null ? cargoAnchor : transform;
            for (int i = 0; i < _cargo.Count; i++)
            {
                LogPiece log = _cargo[i];
                if (log == null)
                {
                    continue;
                }

                float row = i / 2;
                float col = (i % 2 == 0) ? -0.28f : 0.28f;
                Vector3 local = new Vector3(col, 0.12f + row * cargoSlotSpacing.y, 0.15f - row * cargoSlotSpacing.z);
                log.transform.SetParent(anchor, false);
                log.transform.localPosition = local;
                log.transform.localRotation = Quaternion.Euler(0f, 90f, 90f);
                log.transform.localScale = Vector3.one;
            }
        }

        private void EnsureCargoAnchor()
        {
            if (cargoAnchor != null)
            {
                return;
            }

            Transform existing = transform.Find("CargoAnchor");
            if (existing != null)
            {
                cargoAnchor = existing;
                return;
            }

            GameObject anchor = new GameObject("CargoAnchor");
            anchor.transform.SetParent(transform, false);
            anchor.transform.localPosition = new Vector3(0f, 0.55f, 0.1f);
            cargoAnchor = anchor.transform;
        }

        private void EnsurePhysicsSetup()
        {
            if (_physicsReady)
            {
                return;
            }

            if (GetComponent<Collider>() == null)
            {
                BoxCollider box = gameObject.AddComponent<BoxCollider>();
                box.center = new Vector3(0f, 0.55f, -0.1f);
                box.size = new Vector3(1.3f, 1.1f, 2.0f);
            }

            // Trigger volume so SellZone dump fires when the bed overlaps the pad.
            BoxCollider dumpTrigger = null;
            BoxCollider[] boxes = GetComponents<BoxCollider>();
            for (int i = 0; i < boxes.Length; i++)
            {
                if (boxes[i] != null && boxes[i].isTrigger)
                {
                    dumpTrigger = boxes[i];
                    break;
                }
            }

            if (dumpTrigger == null)
            {
                dumpTrigger = gameObject.AddComponent<BoxCollider>();
                dumpTrigger.isTrigger = true;
                dumpTrigger.center = new Vector3(0f, 0.45f, 0.1f);
                dumpTrigger.size = new Vector3(1.4f, 0.9f, 1.8f);
            }

            Rigidbody body = GetComponent<Rigidbody>();
            if (body == null)
            {
                body = gameObject.AddComponent<Rigidbody>();
            }

            body.isKinematic = true;
            body.useGravity = false;
            _physicsReady = true;
        }

        private void PlayCue(AudioCueDefinition cue)
        {
            if (audioChannel != null && cue != null)
            {
                audioChannel.RaisePlayAtPoint(cue, transform.position);
            }
        }

        public void SetAudio(AudioEventChannel channel, AudioCueDefinition attach, AudioCueDefinition load, AudioCueDefinition unload)
        {
            audioChannel = channel;
            attachCue = attach;
            loadCue = load;
            unloadCue = unload;
        }

        private void SetState(VehicleWorkState next, bool force = false)
        {
            if (!force && _state == next)
            {
                return;
            }

            VehicleWorkState previous = _state;
            _state = next;

            if (definition != null)
            {
                switch (next)
                {
                    case VehicleWorkState.Working:
                        _stateTimer = definition.WorkDurationSeconds;
                        break;
                    case VehicleWorkState.Unloading:
                        _stateTimer = definition.UnloadDurationSeconds;
                        break;
                    default:
                        _stateTimer = 0f;
                        break;
                }
            }
            else
            {
                _stateTimer = 0f;
            }

            OnStateChanged?.Invoke(previous, next);
        }
    }
}
