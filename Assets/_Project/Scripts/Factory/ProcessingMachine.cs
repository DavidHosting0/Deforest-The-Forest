using System;
using UnityEngine;

namespace DeForest.Factory
{
    /// <summary>
    /// Buffered processing unit: Idle / MissingInput / Processing / OutputFull / Overclocked.
    /// Driven by <see cref="FactoryManager"/> ticks (no Update allocations).
    /// </summary>
    public class ProcessingMachine : MonoBehaviour
    {
        [Header("Identity")]
        [SerializeField] private string instanceId;
        [SerializeField] private string catalogMachineId = "kreissaege_station";
        [SerializeField] private string displayName = "Kreissäge-Station";

        [Header("Recipe & Buffers")]
        [SerializeField] private MachineRecipeSO recipe;
        [SerializeField] private int inputBufferCapacity = 4;
        [SerializeField] private int outputBufferCapacity = 4;
        [SerializeField] private bool isAutoSeller;

        [Header("Progression")]
        [SerializeField] private int upgradeLevel;
        [SerializeField] private int overclockLevel;
        [Tooltip("Per upgrade level: +10% process speed.")]
        [SerializeField] private float upgradeSpeedBonusPerLevel = 0.1f;
        [Tooltip("Per overclock level: +25% process speed while overclocked.")]
        [SerializeField] private float overclockSpeedBonusPerLevel = 0.25f;

        private int _inputCount;
        private FactoryItemType _inputType = FactoryItemType.None;
        private int _outputCount;
        private FactoryItemType _outputType = FactoryItemType.None;
        private float _processTimer;
        private bool _isProcessing;
        private bool _overclockActive = true;
        private bool _poweredOn = true;
        private MachineProcessState _state = MachineProcessState.Idle;

        public string InstanceId => string.IsNullOrEmpty(instanceId) ? name : instanceId;
        public string CatalogMachineId => catalogMachineId;
        public string DisplayName => displayName;
        public MachineRecipeSO Recipe => recipe;
        public int UpgradeLevel => upgradeLevel;
        public int OverclockLevel => overclockLevel;
        public bool IsAutoSeller => isAutoSeller;
        public bool OverclockActive => _overclockActive && overclockLevel > 0;
        public MachineProcessState State => _state;
        public bool PoweredOn => _poweredOn;
        /// <summary>True while a craft is actively in progress and the machine has power.</summary>
        public bool IsRunning => _poweredOn && _isProcessing;
        public int FreeInputSpace => Mathf.Max(0, InputCapacity - _inputCount);
        public int InputCount => _inputCount;
        public int OutputCount => _outputCount;
        public FactoryItemType InputStoredType => _inputType;
        public FactoryItemType OutputStoredType => _outputType;
        public int InputCapacity => Mathf.Max(1, inputBufferCapacity);
        public int OutputCapacity => Mathf.Max(0, outputBufferCapacity);
        public float ProcessProgress
        {
            get
            {
                float duration = GetEffectiveProcessSeconds();
                return duration > 0f ? Mathf.Clamp01(_processTimer / duration) : 0f;
            }
        }

        public bool IsBottleneck =>
            _state == MachineProcessState.MissingInput ||
            _state == MachineProcessState.OutputFull;

        public event Action<ProcessingMachine, MachineProcessState> OnStateChanged;
        public event Action<ProcessingMachine> OnCraftCompleted;
        public event Action<ProcessingMachine, bool> OnPowerChanged;

        public void ConfigureFromCatalog(FactoryMachineCatalogEntry entry, MachineRecipeSO boundRecipe)
        {
            catalogMachineId = entry.machineId;
            displayName = entry.displayName;
            recipe = boundRecipe;
            inputBufferCapacity = Mathf.Max(1, entry.inputBufferCapacity);
            outputBufferCapacity = Mathf.Max(0, entry.outputBufferCapacity);
            isAutoSeller = entry.isAutoSeller;
            if (string.IsNullOrEmpty(instanceId))
            {
                instanceId = Guid.NewGuid().ToString("N");
            }
        }

        /// <summary>Stable id for scene-authored machines (e.g. the starter-house sell port) so saved belt links resolve.</summary>
        public void SetInstanceId(string id)
        {
            if (!string.IsNullOrEmpty(id))
            {
                instanceId = id;
            }
        }

        public void SetRecipe(MachineRecipeSO next)
        {
            recipe = next;
            RefreshState();
        }

        public void SetOverclockActive(bool active)
        {
            _overclockActive = active;
            RefreshState();
        }

        public void SetPoweredOn(bool on)
        {
            if (_poweredOn == on)
            {
                return;
            }

            _poweredOn = on;
            OnPowerChanged?.Invoke(this, _poweredOn);
        }

        public bool CanAcceptInput(FactoryItemType type, int amount = 1)
        {
            if (type == FactoryItemType.None || amount <= 0)
            {
                return false;
            }

            if (isAutoSeller)
            {
                if (_inputCount > 0 && _inputType != type)
                {
                    return false;
                }

                return _inputCount + amount <= InputCapacity;
            }

            if (!AcceptsInputType(type, out FactoryItemType normalizedType))
            {
                return false;
            }

            if (_inputCount > 0 && _inputType != normalizedType)
            {
                return false;
            }

            return _inputCount + amount <= InputCapacity;
        }

        public void SetUpgradeLevel(int level) => upgradeLevel = Mathf.Max(0, level);
        public void SetOverclockLevel(int level) => overclockLevel = Mathf.Max(0, level);

        public bool TryAcceptInput(FactoryItemType type, int amount = 1)
        {
            if (type == FactoryItemType.None || amount <= 0)
            {
                return false;
            }

            if (isAutoSeller)
            {
                // Auto-seller accepts any sellable type into the input buffer.
                if (_inputCount > 0 && _inputType != type)
                {
                    return false;
                }

                if (_inputCount + amount > InputCapacity)
                {
                    return false;
                }

                _inputType = type;
                _inputCount += amount;
                RefreshState();
                return true;
            }

            if (!AcceptsInputType(type, out FactoryItemType normalizedType))
            {
                return false;
            }

            if (_inputCount > 0 && _inputType != normalizedType)
            {
                return false;
            }

            if (_inputCount + amount > InputCapacity)
            {
                return false;
            }

            _inputType = normalizedType;
            _inputCount += amount;
            RefreshState();
            return true;
        }

        private bool AcceptsInputType(FactoryItemType type, out FactoryItemType normalizedType)
        {
            normalizedType = type;
            if (type == FactoryItemType.None || recipe == null)
            {
                return false;
            }

            if (type == recipe.InputType)
            {
                return true;
            }

            if (recipe.InputType == FactoryItemType.RawLog &&
                type == FactoryItemType.DebarkedLog &&
                !string.Equals(catalogMachineId, "entrinder", StringComparison.OrdinalIgnoreCase))
            {
                normalizedType = FactoryItemType.RawLog;
                return true;
            }

            return false;
        }

        public int TryPullOutput(FactoryItemType expectedType, int maxAmount)
        {
            if (maxAmount <= 0 || _outputCount <= 0)
            {
                return 0;
            }

            if (expectedType != FactoryItemType.None && _outputType != expectedType)
            {
                return 0;
            }

            int taken = Mathf.Min(maxAmount, _outputCount);
            _outputCount -= taken;
            if (_outputCount <= 0)
            {
                _outputCount = 0;
                _outputType = FactoryItemType.None;
            }

            RefreshState();
            return taken;
        }

        /// <summary>Drains the input buffer (used by Auto-Seller cash-out).</summary>
        public int TryPullInput(FactoryItemType expectedType, int maxAmount)
        {
            if (maxAmount <= 0 || _inputCount <= 0)
            {
                return 0;
            }

            if (expectedType != FactoryItemType.None && _inputType != expectedType)
            {
                return 0;
            }

            int taken = Mathf.Min(maxAmount, _inputCount);
            _inputCount -= taken;
            if (_inputCount <= 0)
            {
                _inputCount = 0;
                _inputType = FactoryItemType.None;
            }

            RefreshState();
            return taken;
        }

        /// <summary>Peeks the output type currently buffered.</summary>
        public bool TryPeekOutput(out FactoryItemType type, out int count)
        {
            type = _outputType;
            count = _outputCount;
            return count > 0 && type != FactoryItemType.None;
        }

        /// <summary>
        /// Advances machine simulation by <paramref name="deltaTime"/>.
        /// For auto-sellers, completed "crafts" mean goods are ready to cash out via FactoryManager.
        /// </summary>
        public void Tick(float deltaTime)
        {
            if (deltaTime <= 0f)
            {
                return;
            }

            if (isAutoSeller)
            {
                TickAutoSeller();
                return;
            }

            if (!_poweredOn)
            {
                return;
            }

            if (recipe == null)
            {
                SetState(MachineProcessState.Idle);
                return;
            }

            if (_isProcessing)
            {
                _processTimer += deltaTime;
                float duration = GetEffectiveProcessSeconds();
                if (_processTimer >= duration)
                {
                    CompleteCraft();
                }
                else
                {
                    SetState(OverclockActive ? MachineProcessState.Overclocked : MachineProcessState.Processing);
                }

                return;
            }

            if (!CanStartCraft(out MachineProcessState blocked))
            {
                SetState(blocked);
                return;
            }

            _inputCount -= recipe.InputAmount;
            if (_inputCount <= 0)
            {
                _inputCount = 0;
                _inputType = FactoryItemType.None;
            }

            _isProcessing = true;
            _processTimer = 0f;
            SetState(OverclockActive ? MachineProcessState.Overclocked : MachineProcessState.Processing);
        }

        public float GetEffectiveProcessSeconds()
        {
            if (recipe == null)
            {
                return 1f;
            }

            float speed = 1f + upgradeLevel * upgradeSpeedBonusPerLevel;
            if (OverclockActive)
            {
                speed += overclockLevel * overclockSpeedBonusPerLevel;
            }

            return recipe.ProcessTimeSeconds / Mathf.Max(0.1f, speed);
        }

        public FactoryMachineSaveData CaptureSave()
        {
            return new FactoryMachineSaveData
            {
                instanceId = InstanceId,
                catalogMachineId = catalogMachineId,
                displayName = displayName,
                recipeId = recipe != null ? recipe.RecipeId : string.Empty,
                upgradeLevel = upgradeLevel,
                overclockLevel = overclockLevel,
                overclockActive = _overclockActive,
                inputCount = _inputCount,
                inputType = (int)_inputType,
                outputCount = _outputCount,
                outputType = (int)_outputType,
                processTimer = _processTimer,
                isProcessing = _isProcessing,
                isAutoSeller = isAutoSeller,
                poweredOff = !_poweredOn,
                inputBufferCapacity = inputBufferCapacity,
                outputBufferCapacity = outputBufferCapacity,
                posX = transform.position.x,
                posY = transform.position.y,
                posZ = transform.position.z
            };
        }

        public void ApplySave(FactoryMachineSaveData data, MachineRecipeSO boundRecipe)
        {
            instanceId = data.instanceId;
            catalogMachineId = data.catalogMachineId;
            displayName = data.displayName;
            recipe = boundRecipe;
            upgradeLevel = Mathf.Max(0, data.upgradeLevel);
            overclockLevel = Mathf.Max(0, data.overclockLevel);
            _overclockActive = data.overclockActive;
            _inputCount = Mathf.Max(0, data.inputCount);
            _inputType = (FactoryItemType)data.inputType;
            _outputCount = Mathf.Max(0, data.outputCount);
            _outputType = (FactoryItemType)data.outputType;
            _processTimer = Mathf.Max(0f, data.processTimer);
            _isProcessing = data.isProcessing;
            isAutoSeller = data.isAutoSeller;
            _poweredOn = !data.poweredOff;
            inputBufferCapacity = Mathf.Max(1, data.inputBufferCapacity);
            outputBufferCapacity = Mathf.Max(0, data.outputBufferCapacity);
            RefreshState();
        }

        private void TickAutoSeller()
        {
            // Auto-seller holds goods in the input buffer; FactoryManager drains & sells them.
            if (_inputCount <= 0)
            {
                SetState(MachineProcessState.MissingInput);
                return;
            }

            SetState(MachineProcessState.Idle);
        }

        private bool CanStartCraft(out MachineProcessState blocked)
        {
            blocked = MachineProcessState.Idle;
            if (recipe == null)
            {
                blocked = MachineProcessState.Idle;
                return false;
            }

            if (_inputCount < recipe.InputAmount || _inputType != recipe.InputType)
            {
                blocked = MachineProcessState.MissingInput;
                return false;
            }

            if (_outputCount > 0 && _outputType != recipe.OutputType)
            {
                blocked = MachineProcessState.OutputFull;
                return false;
            }

            if (_outputCount + recipe.OutputAmount > OutputCapacity)
            {
                blocked = MachineProcessState.OutputFull;
                return false;
            }

            return true;
        }

        private void CompleteCraft()
        {
            _isProcessing = false;
            _processTimer = 0f;

            if (recipe == null)
            {
                RefreshState();
                return;
            }

            if (_outputCount > 0 && _outputType != recipe.OutputType)
            {
                // Should not happen if CanStartCraft gated correctly — park as OutputFull.
                SetState(MachineProcessState.OutputFull);
                return;
            }

            _outputType = recipe.OutputType;
            _outputCount += recipe.OutputAmount;
            OnCraftCompleted?.Invoke(this);
            RefreshState();
        }

        private void RefreshState()
        {
            if (isAutoSeller)
            {
                SetState(_inputCount > 0 ? MachineProcessState.Idle : MachineProcessState.MissingInput);
                return;
            }

            if (_isProcessing)
            {
                SetState(OverclockActive ? MachineProcessState.Overclocked : MachineProcessState.Processing);
                return;
            }

            if (!CanStartCraft(out MachineProcessState blocked))
            {
                SetState(blocked);
                return;
            }

            SetState(MachineProcessState.Idle);
        }

        private void SetState(MachineProcessState next)
        {
            if (_state == next)
            {
                return;
            }

            _state = next;
            OnStateChanged?.Invoke(this, _state);
        }
    }

    [Serializable]
    public class FactoryMachineSaveData
    {
        public string instanceId;
        public string catalogMachineId;
        public string displayName;
        public string recipeId;
        public int upgradeLevel;
        public int overclockLevel;
        public bool overclockActive;
        public int inputCount;
        public int inputType;
        public int outputCount;
        public int outputType;
        public float processTimer;
        public bool isProcessing;
        public bool isAutoSeller;
        public bool poweredOff;
        public int inputBufferCapacity;
        public int outputBufferCapacity;
        public float posX;
        public float posY;
        public float posZ;
    }
}
