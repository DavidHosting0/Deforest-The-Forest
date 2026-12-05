using System.Text;
using TMPro;
using UnityEngine;
using DeforestTheForest.Core;
using DeforestTheForest.Player;
using DeforestTheForest.TreesAndLogs;

namespace DeForest.Factory
{
    /// <summary>
    /// Player-facing side of a placed <see cref="ProcessingMachine"/>:
    /// [E] insert logs (carried log, otherwise from the resource inventory) or take finished goods,
    /// [F] power switch, plus a world-space status board and INPUT / OUTPUT labels at the belt ports.
    /// </summary>
    public class FactoryMachineStation : MonoBehaviour, IInteractable, ICarryReceiver, ISecondaryInteractable
    {
        private const float LabelRefreshSeconds = 0.15f;

        private FactoryManager _manager;
        private ProcessingMachine _machine;
        private TextMeshPro _statusLabel;
        private TextMeshPro _inLabel;
        private TextMeshPro _outLabel;
        private float _nextRefresh;
        private string _flash;
        private float _flashUntil;

        public ProcessingMachine Machine => _machine;

        public void Bind(FactoryManager manager, ProcessingMachine machine)
        {
            _manager = manager;
            _machine = machine;
            BuildLabels();
            RefreshLabels();
        }

        private string MachineName => _machine != null && !string.IsNullOrEmpty(_machine.DisplayName) ? _machine.DisplayName : "Machine";

        public string InteractionPrompt
        {
            get
            {
                if (_machine == null || _manager == null)
                {
                    return string.Empty;
                }

                string power = _machine.PoweredOn ? "[F] Power off  ·  Machine" : "[F] Power on  ·  Machine";
                string main;
                FactoryItemType inType = _machine.Recipe != null ? _machine.Recipe.InputType : FactoryItemType.None;
                int inventory = inType != FactoryItemType.None ? _manager.GetInventoryItemCount(inType) : 0;
                int fits = Mathf.Min(inventory, _machine.FreeInputSpace);
                if (fits > 0)
                {
                    main = $"[E] Insert  ·  {fits} {ShortName(inType)}";
                }
                else if (_machine.OutputCount > 0)
                {
                    main = $"[E] Take  ·  {_machine.OutputCount} {ShortName(_machine.OutputStoredType)}";
                }
                else
                {
                    main = "[E] Feed  ·  Log";
                }

                return $"{main}  |  {power}";
            }
        }

        public string CarryPrompt => _machine == null
            ? string.Empty
            : $"[E] Insert  ·  {MachineName}  ·  {_machine.InputCount}/{_machine.InputCapacity}";

        public bool CanInteract(GameObject interactor) => _machine != null && _manager != null;

        public void Interact(GameObject interactor)
        {
            if (_machine == null || _manager == null)
            {
                return;
            }

            int moved = _manager.TryFeedMachineFromInventory(_machine);
            if (moved > 0)
            {
                Flash($"+{moved} {ShortName(_machine.Recipe.InputType)} inserted");
                return;
            }

            FactoryItemType outType = _machine.OutputStoredType;
            int taken = _manager.TryTakeMachineOutput(_machine);
            if (taken > 0)
            {
                Flash($"Took {taken} {ShortName(outType)}");
                return;
            }

            Flash(_machine.FreeInputSpace <= 0 ? "Input is full" : "Nothing to insert - carry a log here");
        }

        public bool CanSecondaryInteract(GameObject interactor) => _machine != null;

        public void SecondaryInteract(GameObject interactor)
        {
            if (_machine == null)
            {
                return;
            }

            _machine.SetPoweredOn(!_machine.PoweredOn);
            Flash(_machine.PoweredOn ? "Power ON" : "Power OFF");
            if (_manager != null)
            {
                _manager.PersistToSaveSystem();
            }
        }

        public bool CanAcceptCarried(ICarryHandler carrier)
        {
            return _machine != null &&
                   carrier != null &&
                   carrier.HeldItem is LogPiece log &&
                   !log.IsSold &&
                   _machine.CanAcceptInput(ItemTypeOf(log));
        }

        public bool TryAcceptCarried(ICarryHandler carrier)
        {
            if (!CanAcceptCarried(carrier))
            {
                Flash(_machine != null && _machine.FreeInputSpace <= 0 ? "Input is full" : "This machine cannot use that");
                return false;
            }

            LogPiece log = (LogPiece)carrier.HeldItem;
            if (!_machine.TryAcceptInput(ItemTypeOf(log)))
            {
                return false;
            }

            WoodValueLedger ledger = _machine.GetComponent<WoodValueLedger>();
            if (ledger != null)
            {
                ledger.DepositPiece(log);
            }

            if (carrier is PlayerCarryController carry)
            {
                carry.DropHeldItem(false);
            }

            FactoryMachineStation.DisposeLog(log);
            Flash("Log inserted");
            return true;
        }

        public static void DisposeLog(LogPiece log)
        {
            if (log == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(log.gameObject);
            }
            else
            {
                DestroyImmediate(log.gameObject);
            }
        }

        public static FactoryItemType ItemTypeOf(LogPiece log)
        {
            return log != null && log.IsDebarked ? FactoryItemType.DebarkedLog : FactoryItemType.RawLog;
        }

        public static string ShortName(FactoryItemType type)
        {
            switch (type)
            {
                case FactoryItemType.RawLog: return "logs";
                case FactoryItemType.DebarkedLog: return "debarked logs";
                default: return FactoryItemIds.DisplayName(type).ToLowerInvariant();
            }
        }

        private void Flash(string message)
        {
            _flash = message;
            _flashUntil = Time.unscaledTime + 2.5f;
            RefreshLabels();
        }

        private void Update()
        {
            if (Time.unscaledTime >= _nextRefresh)
            {
                _nextRefresh = Time.unscaledTime + LabelRefreshSeconds;
                RefreshLabels();
            }
        }

        private void BuildLabels()
        {
            FactoryMachineVisualFactory.MachineFootprint fp = FactoryMachineVisualFactory.FootprintFor(_machine.CatalogMachineId);
            float topY = fp.center.y + fp.size.y * 0.5f + 0.55f;
            _statusLabel = CreateLabel("StatusBoard", transform, new Vector3(0f, topY, 0f), 0.09f);

            Transform inPort = transform.Find(FactoryMachineVisualFactory.InputPortName);
            Transform outPort = transform.Find(FactoryMachineVisualFactory.OutputPortName);
            if (inPort != null)
            {
                _inLabel = CreateLabel("InputLabel", inPort, new Vector3(-0.2f, 1.45f - inPort.localPosition.y, 0f), 0.08f);
                _inLabel.color = new Color(0.35f, 1f, 0.55f);
                _inLabel.text = "INPUT";
            }

            if (outPort != null)
            {
                _outLabel = CreateLabel("OutputLabel", outPort, new Vector3(0.2f, 1.45f - outPort.localPosition.y, 0f), 0.08f);
                _outLabel.color = new Color(1f, 0.68f, 0.2f);
                _outLabel.text = "OUTPUT";
            }
        }

        private static TextMeshPro CreateLabel(string name, Transform parent, Vector3 localPos, float scale)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = Vector3.one * scale;

            TextMeshPro tmp = go.AddComponent<TextMeshPro>();
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.fontSize = 36f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.rectTransform.sizeDelta = new Vector2(24f, 6f);
            tmp.outlineWidth = 0.22f;
            tmp.outlineColor = new Color32(10, 12, 14, 255);

            FactoryBillboard billboard = go.AddComponent<FactoryBillboard>();
            billboard.SetRenderers(tmp.GetComponent<MeshRenderer>());
            return tmp;
        }

        public void RefreshStatusBoard() => RefreshLabels();

        private void RefreshLabels()
        {
            if (_statusLabel == null || _machine == null)
            {
                return;
            }

            Color color;
            string status = StatusText(out color);
            StringBuilder sb = new StringBuilder(96);
            sb.Append("<size=70%>").Append(MachineName).Append("</size>\n");
            sb.Append("<color=#").Append(ColorUtility.ToHtmlStringRGB(color)).Append('>').Append(status).Append("</color>");
            if (_machine.Recipe != null)
            {
                sb.Append("\n<size=60%>")
                    .Append(ShortName(_machine.Recipe.InputType)).Append(' ').Append(_machine.InputCount).Append('/').Append(_machine.InputCapacity)
                    .Append("  >  ")
                    .Append(ShortName(_machine.Recipe.OutputType)).Append(' ').Append(_machine.OutputCount).Append('/').Append(_machine.OutputCapacity)
                    .Append("</size>");
            }

            if (!string.IsNullOrEmpty(_flash) && Time.unscaledTime < _flashUntil)
            {
                sb.Append("\n<size=60%><color=#FFE680>").Append(_flash).Append("</color></size>");
            }

            _statusLabel.text = sb.ToString();
        }

        public string StatusText(out Color color)
        {
            if (!_machine.PoweredOn)
            {
                color = new Color(1f, 0.38f, 0.32f);
                return "OFF";
            }

            if (_machine.IsRunning)
            {
                color = new Color(0.4f, 1f, 0.5f);
                return $"RUNNING {Mathf.RoundToInt(_machine.ProcessProgress * 100f)}%";
            }

            switch (_machine.State)
            {
                case MachineProcessState.MissingInput:
                    color = new Color(1f, 0.78f, 0.25f);
                    return _machine.Recipe != null
                        ? $"WAITING FOR {ShortName(_machine.Recipe.InputType).ToUpperInvariant()}"
                        : "WAITING";
                case MachineProcessState.OutputFull:
                    color = new Color(1f, 0.78f, 0.25f);
                    return "OUTPUT FULL";
                default:
                    color = new Color(0.85f, 0.9f, 0.95f);
                    return "READY";
            }
        }
    }
}
