using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using DeforestTheForest.Audio;
using DeforestTheForest.Core;
using DeforestTheForest.EconomyAndUpgrades;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;

namespace DeforestTheForest.Tools
{
    public class ToolController : MonoBehaviour
    {
        [Header("Tools")]
        [Tooltip("Initial unlocked tools in slot order (e.g. Slot 1 = Starter Axe, Slot 2 = Debarking Spud).")]
        [SerializeField] private List<ToolDefinition> unlockedTools = new List<ToolDefinition>();

        [Header("References")]
        [SerializeField] private Transform cameraTransform;
        [SerializeField] private LayerMask toolHitMask = ~0;
        [SerializeField] private FirstPersonToolRig toolRig;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private PlayerCarryController carryController;
        [SerializeField] private UpgradeManager upgradeManager;

        [Header("Audio")]
        [SerializeField] private AudioEventChannel audioChannel;

        [Header("Input")]
        [SerializeField] private int useMouseButton = 0;
        [SerializeField] private bool allowHoldToSwing = true;

        private int _activeToolIndex = -1;
        private float _cooldownTimer;
        private bool _isSwinging;
        private bool _viewModelOverride;

        public ToolDefinition ActiveTool => (_activeToolIndex >= 0 && _activeToolIndex < unlockedTools.Count)
            ? unlockedTools[_activeToolIndex]
            : null;
        public int ActiveToolIndex => _activeToolIndex;
        public IReadOnlyList<ToolDefinition> UnlockedTools => unlockedTools;
        public bool IsSwinging => _isSwinging;

        public event Action<ToolDefinition, int> OnToolEquipped;
        public event Action<ToolDefinition, bool> OnToolHit;

        private void Start()
        {
            if (unlockedTools.Count > 0)
            {
                EquipTool(0);
            }
            else
            {
                // Unequipped / bare-hands start: clear any leftover view model and notify HUD.
                ClearEquippedView();
                OnToolEquipped?.Invoke(null, -1);
            }
        }

        private void Update()
        {
            if (_cooldownTimer > 0f)
            {
                _cooldownTimer -= Time.deltaTime;
            }

            if (playerController != null && (playerController.IsInputLocked || playerController.IsMotorSuppressed))
            {
                return;
            }

            if (DeForest.Factory.FactoryPlacementController.IsAnyPlacing)
            {
                return;
            }

            HandleToolSwitchInput();

            if (carryController != null && carryController.IsCarrying)
            {
                return;
            }

            bool wantsUse = allowHoldToSwing
                ? GameInput.GetMouseButton(useMouseButton)
                : GameInput.GetMouseButtonDown(useMouseButton);

            if (wantsUse)
            {
                TryUseActiveTool();
            }
        }

        public void EquipTool(int index)
        {
            if (index < 0 || index >= unlockedTools.Count)
            {
                return;
            }

            if (index == _activeToolIndex || _isSwinging)
            {
                return;
            }

            _activeToolIndex = index;
            ToolDefinition tool = ActiveTool;

            if (toolRig != null && !_viewModelOverride)
            {
                // Hands (and any tool without a view model) clear the socket so the player looks unequipped.
                toolRig.EquipViewModel(tool != null ? tool.ViewModelPrefab : null);
            }

            OnToolEquipped?.Invoke(tool, _activeToolIndex);
        }

        /// <summary>
        /// Temporarily swaps the hand view model (factory Bauhammer while placing). Does not change the active tool slot.
        /// </summary>
        public void SetViewModelOverride(GameObject runtimeViewModel)
        {
            _viewModelOverride = true;
            if (toolRig != null)
            {
                toolRig.EquipRuntimeViewModel(runtimeViewModel);
            }
        }

        public void ClearViewModelOverride()
        {
            if (!_viewModelOverride)
            {
                return;
            }

            _viewModelOverride = false;
            if (toolRig == null)
            {
                return;
            }

            ToolDefinition tool = ActiveTool;
            toolRig.EquipViewModel(tool != null ? tool.ViewModelPrefab : null);
        }

        public void UnlockTool(ToolDefinition newTool, bool autoEquip = true)
        {
            if (newTool == null || unlockedTools.Contains(newTool))
            {
                return;
            }

            unlockedTools.Add(newTool);
            if (autoEquip)
            {
                EquipTool(unlockedTools.Count - 1);
            }
        }

        public bool OwnsTool(ToolDefinition tool)
        {
            return tool != null && unlockedTools.Contains(tool);
        }

        /// <summary>
        /// Swap two unlocked hotbar slots (drag-rearrange). Keeps the active tool
        /// identity by remapping <see cref="ActiveToolIndex"/> after the swap.
        /// </summary>
        public bool SwapUnlockedTools(int indexA, int indexB)
        {
            if (indexA < 0 || indexB < 0 || indexA >= unlockedTools.Count || indexB >= unlockedTools.Count)
            {
                return false;
            }

            if (indexA == indexB || _isSwinging)
            {
                return false;
            }

            ToolDefinition active = ActiveTool;
            ToolDefinition tmp = unlockedTools[indexA];
            unlockedTools[indexA] = unlockedTools[indexB];
            unlockedTools[indexB] = tmp;

            if (active != null)
            {
                int remapped = unlockedTools.IndexOf(active);
                _activeToolIndex = remapped;
                OnToolEquipped?.Invoke(active, _activeToolIndex);
            }
            else
            {
                OnToolEquipped?.Invoke(null, -1);
            }

            return true;
        }

        public List<string> GetUnlockedToolIds()
        {
            List<string> ids = new List<string>(unlockedTools.Count);
            for (int i = 0; i < unlockedTools.Count; i++)
            {
                if (unlockedTools[i] != null)
                {
                    ids.Add(!string.IsNullOrEmpty(unlockedTools[i].ToolId) ? unlockedTools[i].ToolId : unlockedTools[i].name);
                }
            }

            return ids;
        }

        public void ApplyLoadedToolSelection(int activeIndex)
        {
            if (unlockedTools.Count == 0)
            {
                return;
            }

            int clamped = Mathf.Clamp(activeIndex, 0, unlockedTools.Count - 1);
            _activeToolIndex = -1;
            EquipTool(clamped);
        }

        public bool TryUseActiveTool()
        {
            ToolDefinition tool = ActiveTool;
            if (tool == null || _isSwinging || _cooldownTimer > 0f)
            {
                return false;
            }

            if (playerController != null && !playerController.TryConsumeStamina(tool.StaminaCost))
            {
                return false;
            }

            StatSnapshot stats = upgradeManager != null ? upgradeManager.CurrentStats : StatSnapshot.Default;
            float speedMult = Mathf.Max(0.25f, stats.SwingSpeedMultiplier);
            _cooldownTimer = tool.BaseSwingCooldown / speedMult;

            StartCoroutine(PerformSwingRoutine(tool, stats, speedMult));
            return true;
        }

        private void ClearEquippedView()
        {
            _activeToolIndex = -1;
            if (toolRig != null)
            {
                toolRig.EquipViewModel(null);
            }
        }

        private IEnumerator PerformSwingRoutine(ToolDefinition tool, StatSnapshot stats, float speedMult)
        {
            _isSwinging = true;

            if (toolRig != null)
            {
                toolRig.PlaySwing(speedMult);
            }

            if (audioChannel != null && tool.SwingCue != null)
            {
                audioChannel.RaisePlayAtPoint(tool.SwingCue, transform.position);
            }

            float delay = tool.HitDelaySeconds / speedMult;
            if (delay > 0f)
            {
                yield return new WaitForSeconds(delay);
            }

            ExecuteHitDispatch(tool, stats);

            _isSwinging = false;
        }

        private void ExecuteHitDispatch(ToolDefinition tool, StatSnapshot stats)
        {
            if (cameraTransform == null)
            {
                return;
            }

            Vector3 aim = cameraTransform.forward;
            Vector3 origin = cameraTransform.position;
            Ray ray = new Ray(origin, aim);
            bool chopping = tool.Category == ToolCategory.Axe ||
                            tool.Category == ToolCategory.Saw ||
                            tool.Category == ToolCategory.Hands;
            float range = Mathf.Max(0.5f, tool.HitRange);
            if (chopping && ForestZoneStreamer.Instance != null)
            {
                ForestZoneStreamer.Instance.TryPromoteNearRay(ray, range + 1.2f);
            }

            bool hitSomething = Physics.Raycast(ray, out RaycastHit hit, range, toolHitMask, QueryTriggerInteraction.Collide);

            if (!hitSomething && tool.HitSphereRadius > 0f)
            {
                hitSomething = Physics.SphereCast(ray, tool.HitSphereRadius, out hit, range, toolHitMask, QueryTriggerInteraction.Collide);
            }

            bool isCrit = UnityEngine.Random.value < stats.CritChance;
            float critFactor = isCrit ? stats.CritMultiplier : 1f;

            if (chopping)
            {
                IChoppable choppable = hitSomething ? hit.collider.GetComponentInParent<IChoppable>() : null;
                if ((choppable == null || !choppable.CanBeChopped) && TreeSwingAim.TryFind(ray, range, out ChopableTree tree, out float treeDistance))
                {
                    bool blocked = hitSomething && hit.distance + 0.15f < treeDistance;
                    if (!blocked)
                    {
                        choppable = tree;
                        hit.point = ray.GetPoint(treeDistance);
                        hit.normal = -ray.direction;
                    }
                }

                if (choppable == null || !choppable.CanBeChopped)
                {
                    return;
                }

                float power = (tool.BasePower + stats.ChopDamageBonus) * stats.ChopDamageMultiplier * critFactor;
                ToolHitInfo info = BuildHitInfo(tool, power, isCrit, hit, ray.direction);
                choppable.ApplyChopHit(info);
                ApplyHitFeedback(tool, isCrit, hit.point);
            }
            else if (tool.Category == ToolCategory.Debarker)
            {
                if (!hitSomething)
                {
                    return;
                }

                IDebarkable debarkable = hit.collider.GetComponentInParent<IDebarkable>();
                if (debarkable == null || !debarkable.CanBeDebarked)
                {
                    return;
                }

                float power = tool.BasePower * stats.DebarkSpeedMultiplier * critFactor;
                ToolHitInfo info = BuildHitInfo(tool, power, isCrit, hit, ray.direction);
                debarkable.ApplyDebarkHit(info);
                ApplyHitFeedback(tool, isCrit, hit.point);
            }
        }

        private ToolHitInfo BuildHitInfo(ToolDefinition tool, float power, bool isCrit, RaycastHit hit, Vector3 direction)
        {
            return new ToolHitInfo
            {
                Instigator = gameObject,
                Category = tool.Category,
                Power = power,
                IsCritical = isCrit,
                HitPoint = hit.point,
                HitNormal = hit.normal,
                HitDirection = direction.normalized,
                ToolTier = tool.ToolTier
            };
        }

        private void ApplyHitFeedback(ToolDefinition tool, bool isCrit, Vector3 hitPoint)
        {
            if (playerController != null)
            {
                float impulse = tool.CameraImpulseStrength * (isCrit ? 1.5f : 1f);
                playerController.AddCameraImpulse(impulse);
            }

            if (isCrit && audioChannel != null && tool.CritHitCue != null)
            {
                audioChannel.RaisePlayAtPoint(tool.CritHitCue, hitPoint);
            }

            OnToolHit?.Invoke(tool, isCrit);
        }

        private void HandleToolSwitchInput()
        {
            if (unlockedTools.Count <= 1)
            {
                return;
            }

            if (Machines.VehicleAgent.ActiveDriver != null
                && Machines.VehicleAgent.ActiveDriver.IsBoarded
                && Machines.VehicleAgent.ActiveDriver.SeatCount > 1)
            {
                return;
            }

            for (int i = 0; i < unlockedTools.Count && i < 9; i++)
            {
                if (GameInput.GetKeyDown(KeyCode.Alpha1 + i))
                {
                    EquipTool(i);
                    return;
                }
            }

            // Don't steal mouse-wheel when the world map is open (map owns zoom).
            if (DeforestTheForest.UI.Map.WorldMapScreenUI.Instance != null
                && DeforestTheForest.UI.Map.WorldMapScreenUI.Instance.IsOpen)
            {
                return;
            }

            float scroll = GameInput.ScrollAxis;
            if (scroll > 0.05f)
            {
                int next = (_activeToolIndex + 1) % unlockedTools.Count;
                EquipTool(next);
            }
            else if (scroll < -0.05f)
            {
                int prev = (_activeToolIndex - 1 + unlockedTools.Count) % unlockedTools.Count;
                EquipTool(prev);
            }
        }
    }
}
