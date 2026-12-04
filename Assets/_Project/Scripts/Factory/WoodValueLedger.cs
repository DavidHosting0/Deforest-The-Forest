using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using DeforestTheForest.TreesAndLogs;

namespace DeForest.Factory
{
    /// <summary>Processing stage a ledger lot currently represents (the unit its <see cref="WoodValueLot.units"/> counts).</summary>
    public enum WoodValueStage : byte
    {
        Piece = 0,
        Planks = 1,
        Chips = 2,
        Paper = 3,
        Furniture = 4,
        Other = 5
    }

    /// <summary>How a machine turns the value of the lots it consumes into the value of what it produces.</summary>
    public enum WoodValueTransform : byte
    {
        /// <summary>Value is carried over unchanged (belts, storage, unknown recipes).</summary>
        Passthrough = 0,
        /// <summary>Raw piece -> debarked piece (<c>DebarkedPieceSaleValue</c>).</summary>
        Debark = 1,
        /// <summary>Piece -> species planks (<c>PlanksPerPiece x PlankUnitSaleValue</c>, debarked table when applicable).</summary>
        SawToPlanks = 2,
        /// <summary>Piece -> wood chips (<c>ChipsPerPiece x WoodChipUnitValue</c>).</summary>
        ChipPieces = 3,
        /// <summary>Planks -> paper (+35 % on the plank value).</summary>
        PressPaper = 4,
        /// <summary>Planks -> furniture (+75 % on the plank value).</summary>
        BuildFurniture = 5
    }

    /// <summary>
    /// A bundle of identical-origin goods inside a machine buffer: <c>units</c> items that together are worth
    /// <c>totalValue</c>. Species is an index into <see cref="WoodSpeciesCatalog"/> (never a new <see cref="FactoryItemType"/>).
    /// Public fields keep it JsonUtility-serialisable.
    /// </summary>
    [Serializable]
    public struct WoodValueLot
    {
        /// <summary>Lot without a catalog species. Its value is final: transforms carry it over unchanged.</summary>
        public const int GenericSpecies = -1;
        /// <summary>Produced by pulling several species at once; display only.</summary>
        public const int MixedSpecies = -2;

        public int speciesIndex;
        public bool debarked;
        public WoodValueStage stage;
        public int units;
        public double totalValue;

        public bool HasSpecies => speciesIndex >= 0;
        public double UnitValue => units > 0 ? totalValue / units : 0d;

        public bool TryGetSpec(out WoodSpeciesSpec spec)
        {
            return WoodSpeciesCatalog.TryGetByIndex(speciesIndex, out spec);
        }

        public bool SameKind(in WoodValueLot other)
        {
            return speciesIndex == other.speciesIndex && debarked == other.debarked && stage == other.stage;
        }

        public static WoodValueLot Create(int speciesIndex, bool debarked, WoodValueStage stage, int units, double totalValue)
        {
            return new WoodValueLot
            {
                speciesIndex = speciesIndex,
                debarked = debarked,
                stage = stage,
                units = units,
                totalValue = totalValue
            };
        }
    }

    /// <summary>Pre-computed value of one piece of a species along the whole chain (HUD previews, tooltips, tests).</summary>
    public readonly struct WoodValueQuote
    {
        public readonly WoodSpeciesId Species;
        public readonly bool Debarked;
        public readonly double PieceSaleValue;
        public readonly int PlankUnits;
        public readonly double PlankUnitValue;
        public readonly double PlankValue;
        public readonly int ChipUnits;
        public readonly double ChipValue;
        public readonly double PaperValue;
        public readonly double FurnitureValue;

        public WoodValueQuote(WoodSpeciesId species, bool debarked, double pieceSale, int plankUnits, double plankValue,
            int chipUnits, double chipValue)
        {
            Species = species;
            Debarked = debarked;
            PieceSaleValue = pieceSale;
            PlankUnits = plankUnits;
            PlankValue = plankValue;
            PlankUnitValue = plankUnits > 0 ? plankValue / plankUnits : 0d;
            ChipUnits = chipUnits;
            ChipValue = chipValue;
            PaperValue = plankValue * WoodValueLedger.PaperPressMargin;
            FurnitureValue = plankValue * WoodValueLedger.FurnitureWorkshopMargin;
        }
    }

    /// <summary>
    /// Plain FIFO list of <see cref="WoodValueLot"/>s. Engine-free so the value maths can be unit-tested outside Unity.
    /// Adjacent lots of the same kind are merged to keep the list tiny (a machine buffer holds a handful of species at most).
    /// </summary>
    public sealed class WoodValueBook
    {
        private readonly List<WoodValueLot> _lots = new List<WoodValueLot>(8);
        private readonly int _maxLots;

        public WoodValueBook(int maxLots = 64)
        {
            _maxLots = Math.Max(2, maxLots);
        }

        public IReadOnlyList<WoodValueLot> Lots => _lots;
        public int LotCount => _lots.Count;

        public int TotalUnits
        {
            get
            {
                int sum = 0;
                for (int i = 0; i < _lots.Count; i++)
                {
                    sum += _lots[i].units;
                }

                return sum;
            }
        }

        public double TotalValue
        {
            get
            {
                double sum = 0d;
                for (int i = 0; i < _lots.Count; i++)
                {
                    sum += _lots[i].totalValue;
                }

                return sum;
            }
        }

        public void Clear()
        {
            _lots.Clear();
        }

        public void Add(in WoodValueLot lot)
        {
            if (lot.units <= 0)
            {
                return;
            }

            if (_lots.Count > 0)
            {
                int last = _lots.Count - 1;
                WoodValueLot tail = _lots[last];
                if (tail.SameKind(lot))
                {
                    tail.units += lot.units;
                    tail.totalValue += lot.totalValue;
                    _lots[last] = tail;
                    return;
                }
            }

            if (_lots.Count >= _maxLots)
            {
                // Pathological fragmentation: fold the two oldest lots into one generic lot so value is never lost.
                WoodValueLot a = _lots[0];
                WoodValueLot b = _lots[1];
                WoodValueLot folded = WoodValueLot.Create(
                    a.speciesIndex == b.speciesIndex ? a.speciesIndex : WoodValueLot.MixedSpecies,
                    a.debarked && b.debarked,
                    a.stage,
                    a.units + b.units,
                    a.totalValue + b.totalValue);
                _lots.RemoveRange(0, 2);
                _lots.Insert(0, folded);
            }

            _lots.Add(lot);
        }

        /// <summary>Removes up to <paramref name="units"/> units from the front (FIFO) and appends the removed slices to <paramref name="dest"/>.</summary>
        public int TakeSlices(int units, List<WoodValueLot> dest)
        {
            int remaining = Math.Max(0, units);
            int taken = 0;
            while (remaining > 0 && _lots.Count > 0)
            {
                WoodValueLot lot = _lots[0];
                int take = Math.Min(lot.units, remaining);
                double sliceValue = take == lot.units ? lot.totalValue : lot.totalValue * take / lot.units;
                WoodValueLot slice = lot;
                slice.units = take;
                slice.totalValue = sliceValue;
                dest?.Add(slice);

                lot.units -= take;
                lot.totalValue -= sliceValue;
                if (lot.units <= 0)
                {
                    _lots.RemoveAt(0);
                }
                else
                {
                    _lots[0] = lot;
                }

                remaining -= take;
                taken += take;
            }

            return taken;
        }

        /// <summary>Discards oldest units until at most <paramref name="maxUnits"/> remain (machine buffer was drained elsewhere).</summary>
        public void TrimFrontTo(int maxUnits)
        {
            int excess = TotalUnits - Math.Max(0, maxUnits);
            if (excess > 0)
            {
                TakeSlices(excess, null);
            }
        }

        public double PeekValue(int units)
        {
            int remaining = Math.Max(0, units);
            double value = 0d;
            for (int i = 0; i < _lots.Count && remaining > 0; i++)
            {
                WoodValueLot lot = _lots[i];
                int take = Math.Min(lot.units, remaining);
                value += take == lot.units ? lot.totalValue : lot.totalValue * take / lot.units;
                remaining -= take;
            }

            return value;
        }

        public void CopyTo(List<WoodValueLot> dest)
        {
            dest.AddRange(_lots);
        }

        public void ReplaceWith(IReadOnlyList<WoodValueLot> lots)
        {
            _lots.Clear();
            if (lots == null)
            {
                return;
            }

            for (int i = 0; i < lots.Count; i++)
            {
                WoodValueLot l = lots[i];
                if (l.units > 0 && l.totalValue >= 0d)
                {
                    _lots.Add(l);
                }
            }
        }

        /// <summary>Merges slices into one display lot. Differing species become <see cref="WoodValueLot.MixedSpecies"/>.</summary>
        public static WoodValueLot Merge(IReadOnlyList<WoodValueLot> slices)
        {
            WoodValueLot merged = default;
            if (slices == null || slices.Count == 0)
            {
                merged.speciesIndex = WoodValueLot.GenericSpecies;
                merged.stage = WoodValueStage.Other;
                return merged;
            }

            merged = slices[0];
            for (int i = 1; i < slices.Count; i++)
            {
                WoodValueLot s = slices[i];
                if (s.speciesIndex != merged.speciesIndex)
                {
                    merged.speciesIndex = WoodValueLot.MixedSpecies;
                }

                merged.debarked &= s.debarked;
                merged.units += s.units;
                merged.totalValue += s.totalValue;
            }

            return merged;
        }
    }

    /// <summary>
    /// Species-preserving value ledger of one machine (design doc 4.1 / 5.3.5). Instead of 64 <see cref="FactoryItemType"/> values
    /// (8 species x stage x debarked) the item types stay generic and this component remembers, FIFO, which species/state
    /// the goods in the machine's input and output buffers came from and what they are worth.
    ///
    /// Typical wiring (Stream E, no changes to the item enum needed):
    /// <list type="bullet">
    /// <item>Feeding a piece: after <c>ProcessingMachine.TryAcceptInput(...)</c> succeeded call <see cref="DepositPiece(LogPiece)"/>.</item>
    /// <item>Crafting: with <see cref="autoBindMachine"/> the ledger listens to <c>OnCraftCompleted</c> and converts the consumed lots
    /// (Sawmill: planks, Chipper: chips, Paper Press: +35 %, Furniture Workshop: +75 %) using the machine recipe.</item>
    /// <item>Selling / moving output: <see cref="PeekOutputValue"/> / <see cref="TakeOutputValue"/> / <see cref="TransferOutputTo"/>.</item>
    /// <item>Vehicle modules (MobileSawmill, MobileChipper) have no <c>ProcessingMachine</c>: add the component and call
    /// <see cref="DepositPiece(LogPiece)"/> + <see cref="CommitCraft"/> manually.</item>
    /// </list>
    /// Feeding AncientSequoia (5 x $39 = $195) or Ironwood (4 x $90 = $360) therefore pays the full species plank value,
    /// whatever generic unit count the recipe produces, and the value flows on unchanged into the Paper Press (x1.35) and
    /// Furniture Workshop (x1.75).
    /// </summary>
    [DisallowMultipleComponent]
    public class WoodValueLedger : MonoBehaviour
    {
        public const double PaperPressMargin = 1.35d;
        public const double FurnitureWorkshopMargin = 1.75d;
        public const int PlanksPerPaper = 2;
        public const int PlanksPerFurniture = 3;

        [Header("Binding")]
        [Tooltip("Machine whose OnCraftCompleted drives the ledger. Auto-resolved from this GameObject when empty.")]
        [SerializeField] private ProcessingMachine machine;
        [SerializeField] private bool autoBindMachine = true;

        [Header("Valuation")]
        [Tooltip("Off: debarked planks use the design-table value (TotalPlanksDebarkedValue). On: raw plank value x DebarkedPlankBonusMultiplier (1.15).")]
        [SerializeField] private bool useFlatDebarkedPlankBonus;
        [Tooltip("Safety cap of distinct lots kept per buffer.")]
        [Min(2)]
        [SerializeField] private int maxLotsPerBuffer = 64;

        private WoodValueBook _input;
        private WoodValueBook _output;
        private bool _subscribed;
        private readonly List<WoodValueLot> _scratch = new List<WoodValueLot>(8);

        public event Action<WoodValueLedger> Changed;

        public ProcessingMachine Machine => machine;
        public WoodValueBook InputBook => _input ?? (_input = new WoodValueBook(maxLotsPerBuffer));
        public WoodValueBook OutputBook => _output ?? (_output = new WoodValueBook(maxLotsPerBuffer));
        public bool UseFlatDebarkedPlankBonus
        {
            get => useFlatDebarkedPlankBonus;
            set => useFlatDebarkedPlankBonus = value;
        }

        public int InputUnits => InputBook.TotalUnits;
        public double InputTotalValue => InputBook.TotalValue;

        public int OutputUnits
        {
            get
            {
                SyncOutputWithMachine();
                return OutputBook.TotalUnits;
            }
        }

        public double OutputTotalValue
        {
            get
            {
                SyncOutputWithMachine();
                return OutputBook.TotalValue;
            }
        }

        /// <summary>Average value of one output unit (0 when the output is empty).</summary>
        public double OutputUnitValue
        {
            get
            {
                int units = OutputUnits;
                return units > 0 ? OutputBook.TotalValue / units : 0d;
            }
        }

        #region Unity

        private void Awake()
        {
            if (machine == null && autoBindMachine)
            {
                machine = GetComponent<ProcessingMachine>();
            }
        }

        private void OnEnable()
        {
            if (machine == null && autoBindMachine)
            {
                machine = GetComponent<ProcessingMachine>();
            }

            Subscribe();
        }

        private void OnDisable()
        {
            Unsubscribe();
        }

        private void LateUpdate()
        {
            if (machine != null)
            {
                SyncOutputWithMachine();
            }
        }

        private void Subscribe()
        {
            if (_subscribed || machine == null || !autoBindMachine)
            {
                return;
            }

            machine.OnCraftCompleted += HandleCraftCompleted;
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!_subscribed)
            {
                return;
            }

            if (machine != null)
            {
                machine.OnCraftCompleted -= HandleCraftCompleted;
            }

            _subscribed = false;
        }

        public void BindMachine(ProcessingMachine target)
        {
            Unsubscribe();
            machine = target;
            if (isActiveAndEnabled)
            {
                Subscribe();
            }
        }

        #endregion

        #region Deposit

        public void DepositInput(in WoodValueLot lot)
        {
            InputBook.Add(lot);
            RaiseChanged();
        }

        /// <summary>Registers <paramref name="count"/> pieces of a species as machine input.</summary>
        public void DepositPieces(WoodSpeciesId species, bool debarked, int count = 1)
        {
            if (count <= 0)
            {
                return;
            }

            WoodSpeciesSpec spec = WoodSpeciesCatalog.Get(species);
            DepositInput(WoodValueLot.Create((int)species, debarked, WoodValueStage.Piece, count, count * GetPieceSaleValue(spec, debarked)));
        }

        /// <summary>
        /// Registers a fed <see cref="LogPiece"/>. Returns false when its tree definition is not a catalog species;
        /// the machine then falls back to the recipe's generic value for that unit.
        /// </summary>
        public bool DepositPiece(LogPiece piece)
        {
            if (piece == null || !WoodSpeciesCatalog.TryGet(piece.Definition, out WoodSpeciesSpec spec))
            {
                return false;
            }

            DepositPieces(spec.Id, piece.IsDebarked, 1);
            return true;
        }

        /// <summary>Registers a piece that is already planks (e.g. pre-sawn planks moved in from a mobile sawmill).</summary>
        public void DepositPlanks(WoodSpeciesId species, bool debarked, int pieces)
        {
            if (pieces <= 0)
            {
                return;
            }

            WoodSpeciesSpec spec = WoodSpeciesCatalog.Get(species);
            DepositInput(WoodValueLot.Create((int)species, debarked, WoodValueStage.Planks,
                pieces * spec.PlanksPerPiece, pieces * GetPlankValuePerPiece(spec, debarked, useFlatDebarkedPlankBonus)));
        }

        #endregion

        #region Craft / output

        /// <summary>
        /// Consumes <paramref name="inputUnits"/> from the input FIFO, converts them and appends <paramref name="outputUnits"/>
        /// generic units carrying the converted value to the output FIFO. <paramref name="fallbackValueForCraft"/> is the
        /// final value of one full craft, used for the part of the input the ledger never saw (legacy feed paths).
        /// </summary>
        public bool CommitCraft(WoodValueTransform transform, int inputUnits, int outputUnits, double fallbackValueForCraft = 0d)
        {
            bool ok = Process(InputBook, OutputBook, transform, inputUnits, outputUnits, fallbackValueForCraft, useFlatDebarkedPlankBonus);
            if (ok)
            {
                RaiseChanged();
            }

            return ok;
        }

        private void HandleCraftCompleted(ProcessingMachine m)
        {
            MachineRecipeSO recipe = m != null ? m.Recipe : null;
            if (recipe == null)
            {
                return;
            }

            // The machine already booked this craft's output; the ledger must hold exactly the units that were there before it.
            OutputBook.TrimFrontTo(Mathf.Max(0, m.OutputCount - recipe.OutputAmount));
            CommitCraft(InferTransform(recipe.InputType, recipe.OutputType), recipe.InputAmount, recipe.OutputAmount, recipe.SaleValuePerCraft);
        }

        /// <summary>Drops output lots that the machine no longer holds (a belt or the player pulled them).</summary>
        public void SyncOutputWithMachine()
        {
            if (machine == null || _output == null)
            {
                return;
            }

            int machineUnits = machine.OutputCount;
            if (_output.TotalUnits > machineUnits)
            {
                _output.TrimFrontTo(machineUnits);
            }
        }

        public double PeekOutputValue(int units)
        {
            SyncOutputWithMachine();
            return OutputBook.PeekValue(units);
        }

        /// <summary>
        /// Takes up to <paramref name="units"/> from the output FIFO (call right after the machine output was pulled, or instead of
        /// asking the machine) and returns their total value, e.g. for the sell port. <paramref name="taken"/> is the merged display lot.
        /// </summary>
        public double TakeOutputValue(int units, out WoodValueLot taken)
        {
            SyncOutputWithMachine();
            _scratch.Clear();
            OutputBook.TakeSlices(units, _scratch);
            taken = WoodValueBook.Merge(_scratch);
            RaiseChanged();
            return taken.totalValue;
        }

        public double TakeInputValue(int units, out WoodValueLot taken)
        {
            _scratch.Clear();
            InputBook.TakeSlices(units, _scratch);
            taken = WoodValueBook.Merge(_scratch);
            RaiseChanged();
            return taken.totalValue;
        }

        /// <summary>Moves output lots (keeping species, debarked state and value) into another ledger's input FIFO, e.g. Sawmill -> Paper Press.</summary>
        public int TransferOutputTo(WoodValueLedger target, int units)
        {
            if (target == null || target == this)
            {
                return 0;
            }

            SyncOutputWithMachine();
            _scratch.Clear();
            int moved = OutputBook.TakeSlices(units, _scratch);
            for (int i = 0; i < _scratch.Count; i++)
            {
                target.InputBook.Add(_scratch[i]);
            }

            _scratch.Clear();
            if (moved > 0)
            {
                RaiseChanged();
                target.RaiseChanged();
            }

            return moved;
        }

        public void ClearAll()
        {
            InputBook.Clear();
            OutputBook.Clear();
            RaiseChanged();
        }

        private void RaiseChanged()
        {
            Changed?.Invoke(this);
        }

        #endregion

        #region Save / Restore

        [Serializable]
        public class SaveData
        {
            public string machineInstanceId;
            public WoodValueLot[] input;
            public WoodValueLot[] output;
        }

        public SaveData Capture()
        {
            SyncOutputWithMachine();
            List<WoodValueLot> inLots = new List<WoodValueLot>();
            List<WoodValueLot> outLots = new List<WoodValueLot>();
            InputBook.CopyTo(inLots);
            OutputBook.CopyTo(outLots);
            return new SaveData
            {
                machineInstanceId = machine != null ? machine.InstanceId : name,
                input = inLots.ToArray(),
                output = outLots.ToArray()
            };
        }

        public void Restore(SaveData data)
        {
            InputBook.Clear();
            OutputBook.Clear();
            if (data == null)
            {
                return;
            }

            InputBook.ReplaceWith(data.input);
            OutputBook.ReplaceWith(data.output);
            SyncOutputWithMachine();
            RaiseChanged();
        }

        public string ToJson()
        {
            return JsonUtility.ToJson(Capture());
        }

        public void FromJson(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return;
            }

            Restore(JsonUtility.FromJson<SaveData>(json));
        }

        #endregion

        #region Static value helpers

        public static double GetPieceSaleValue(in WoodSpeciesSpec spec, bool debarked)
        {
            return debarked ? spec.DebarkedPieceSaleValue : spec.PieceSaleValue;
        }

        /// <summary>
        /// Plank payout of ONE piece: raw = <c>PlanksPerPiece x PlankUnitSaleValue</c> (AncientSequoia 5 x $39 = $195, Ironwood 4 x $90 = $360);
        /// debarked = design table value (<c>TotalPlanksDebarkedValue / PieceCount</c>, ~+15 %) or raw x 1.15 when <paramref name="flatBonus"/>.
        /// </summary>
        public static double GetPlankValuePerPiece(in WoodSpeciesSpec spec, bool debarked, bool flatBonus = false)
        {
            double raw = spec.PlanksPerPiece * spec.PlankUnitSaleValue;
            if (!debarked)
            {
                return raw;
            }

            return flatBonus
                ? raw * WoodEconomyConstants.DebarkedPlankBonusMultiplier
                : spec.TotalPlanksDebarkedValue / Math.Max(1, spec.PieceCount);
        }

        public static double GetChipValuePerPiece(in WoodSpeciesSpec spec)
        {
            return spec.ChipsPerPiece * WoodEconomyConstants.WoodChipUnitValue;
        }

        public static WoodValueQuote Quote(in WoodSpeciesSpec spec, bool debarked, bool flatBonus = false)
        {
            return new WoodValueQuote(
                spec.Id,
                debarked,
                GetPieceSaleValue(spec, debarked),
                spec.PlanksPerPiece,
                GetPlankValuePerPiece(spec, debarked, flatBonus),
                spec.ChipsPerPiece,
                GetChipValuePerPiece(spec));
        }

        /// <summary>Picks the value transform of a machine from its recipe item types (no new enum entries needed).</summary>
        public static WoodValueTransform InferTransform(FactoryItemType input, FactoryItemType output)
        {
            bool logInput = input == FactoryItemType.RawLog || input == FactoryItemType.DebarkedLog;
            if (logInput)
            {
                switch (output)
                {
                    case FactoryItemType.Planks: return WoodValueTransform.SawToPlanks;
                    case FactoryItemType.WoodChips: return WoodValueTransform.ChipPieces;
                    case FactoryItemType.DebarkedLog: return input == FactoryItemType.RawLog ? WoodValueTransform.Debark : WoodValueTransform.Passthrough;
                    default: return WoodValueTransform.Passthrough;
                }
            }

            if (input == FactoryItemType.Planks)
            {
                switch (output)
                {
                    case FactoryItemType.Paper: return WoodValueTransform.PressPaper;
                    case FactoryItemType.Furniture: return WoodValueTransform.BuildFurniture;
                    default: return WoodValueTransform.Passthrough;
                }
            }

            return WoodValueTransform.Passthrough;
        }

        /// <summary>
        /// Engine-free craft step: FIFO-consume <paramref name="inputUnits"/> from <paramref name="input"/>, convert every slice with
        /// <paramref name="transform"/> and append <paramref name="outputUnits"/> units to <paramref name="output"/> (value is split
        /// across output units in proportion to the consumed slices, so no cent is lost or invented).
        /// </summary>
        public static bool Process(WoodValueBook input, WoodValueBook output, WoodValueTransform transform, int inputUnits,
            int outputUnits, double fallbackValueForCraft, bool flatDebarkedPlankBonus)
        {
            if (input == null || output == null || inputUnits <= 0 || outputUnits <= 0)
            {
                return false;
            }

            List<WoodValueLot> slices = new List<WoodValueLot>(4);
            int taken = input.TakeSlices(inputUnits, slices);
            int shortfall = inputUnits - taken;
            if (shortfall > 0)
            {
                slices.Add(WoodValueLot.Create(WoodValueLot.GenericSpecies, false, WoodValueStage.Other, shortfall,
                    Math.Max(0d, fallbackValueForCraft) * shortfall / inputUnits));
            }

            int consumed = 0;
            int emittedBefore = 0;
            double pendingValue = 0d;
            for (int i = 0; i < slices.Count; i++)
            {
                WoodValueLot slice = slices[i];
                consumed += slice.units;
                int emittedAfter = i == slices.Count - 1
                    ? outputUnits
                    : (int)((long)outputUnits * consumed / inputUnits);
                int sliceOut = emittedAfter - emittedBefore;
                emittedBefore = emittedAfter;

                ConvertSlice(transform, slice, flatDebarkedPlankBonus, out WoodValueStage stageOut, out bool debarkedOut, out double valueOut);
                pendingValue += valueOut;
                if (sliceOut <= 0)
                {
                    continue;
                }

                output.Add(WoodValueLot.Create(slice.speciesIndex, debarkedOut, stageOut, sliceOut, pendingValue));
                pendingValue = 0d;
            }

            return true;
        }

        private static void ConvertSlice(WoodValueTransform transform, in WoodValueLot slice, bool flat,
            out WoodValueStage stageOut, out bool debarkedOut, out double valueOut)
        {
            stageOut = slice.stage;
            debarkedOut = slice.debarked;
            valueOut = slice.totalValue;

            if (!slice.TryGetSpec(out WoodSpeciesSpec spec))
            {
                stageOut = StageOf(transform, slice.stage);
                return;
            }

            bool isPiece = slice.stage == WoodValueStage.Piece;
            switch (transform)
            {
                case WoodValueTransform.Debark:
                    if (isPiece)
                    {
                        debarkedOut = true;
                        valueOut = slice.units * GetPieceSaleValue(spec, true);
                    }

                    break;
                case WoodValueTransform.SawToPlanks:
                    stageOut = WoodValueStage.Planks;
                    if (isPiece)
                    {
                        valueOut = slice.units * GetPlankValuePerPiece(spec, slice.debarked, flat);
                    }

                    break;
                case WoodValueTransform.ChipPieces:
                    stageOut = WoodValueStage.Chips;
                    if (isPiece)
                    {
                        valueOut = slice.units * GetChipValuePerPiece(spec);
                    }

                    break;
                case WoodValueTransform.PressPaper:
                    stageOut = WoodValueStage.Paper;
                    valueOut = (isPiece ? slice.units * GetPlankValuePerPiece(spec, slice.debarked, flat) : slice.totalValue) * PaperPressMargin;
                    break;
                case WoodValueTransform.BuildFurniture:
                    stageOut = WoodValueStage.Furniture;
                    valueOut = (isPiece ? slice.units * GetPlankValuePerPiece(spec, slice.debarked, flat) : slice.totalValue) * FurnitureWorkshopMargin;
                    break;
            }
        }

        private static WoodValueStage StageOf(WoodValueTransform transform, WoodValueStage current)
        {
            switch (transform)
            {
                case WoodValueTransform.SawToPlanks: return WoodValueStage.Planks;
                case WoodValueTransform.ChipPieces: return WoodValueStage.Chips;
                case WoodValueTransform.PressPaper: return WoodValueStage.Paper;
                case WoodValueTransform.BuildFurniture: return WoodValueStage.Furniture;
                default: return current;
            }
        }

        #endregion

        #region Self test

        /// <summary>
        /// Pure-maths regression test of the value propagation (no scene needed). Verifies the headline numbers of the design doc:
        /// Sequoia 5 x $39 = $195, Ironwood 4 x $90 = $360, Paper x1.35, Furniture x1.75, FIFO species mixing and no value drift.
        /// </summary>
        public static bool RunSelfTest(out string report)
        {
            StringBuilder sb = new StringBuilder();
            int errors = 0;

            void Expect(bool condition, string message)
            {
                if (!condition)
                {
                    errors++;
                    sb.AppendLine("FAIL " + message);
                }
            }

            bool Near(double a, double b) => Math.Abs(a - b) < 1e-6;

            WoodSpeciesSpec sequoia = WoodSpeciesCatalog.Get(WoodSpeciesId.AncientSequoia);
            WoodSpeciesSpec ironwood = WoodSpeciesCatalog.Get(WoodSpeciesId.Ironwood);
            Expect(Near(GetPlankValuePerPiece(sequoia, false), 195d), "Sequoia raw piece planks != 5 x $39 = $195");
            Expect(Near(GetPlankValuePerPiece(ironwood, false), 360d), "Ironwood raw piece planks != 4 x $90 = $360");

            for (int i = 0; i < WoodSpeciesCatalog.SpeciesCount; i++)
            {
                WoodSpeciesSpec s = WoodSpeciesCatalog.All[i];
                Expect(Near(GetPlankValuePerPiece(s, false) * s.PieceCount, s.TotalPlanksRawValue), s.Id + " raw plank table drift");
                Expect(Near(GetPlankValuePerPiece(s, true) * s.PieceCount, s.TotalPlanksDebarkedValue), s.Id + " debarked plank table drift");
                Expect(Near(GetChipValuePerPiece(s) * s.PieceCount, s.TotalChipsValue), s.Id + " chip value drift");
                Expect(GetPlankValuePerPiece(s, true) > GetPlankValuePerPiece(s, false), s.Id + " debarked planks not worth more");
            }

            WoodValueBook sawIn = new WoodValueBook();
            WoodValueBook sawOut = new WoodValueBook();
            sawIn.Add(WoodValueLot.Create((int)WoodSpeciesId.AncientSequoia, false, WoodValueStage.Piece, 1, sequoia.PieceSaleValue));
            sawIn.Add(WoodValueLot.Create((int)WoodSpeciesId.Softwood, false, WoodValueStage.Piece, 1, WoodSpeciesCatalog.Get(WoodSpeciesId.Softwood).PieceSaleValue));
            Process(sawIn, sawOut, WoodValueTransform.SawToPlanks, 1, 2, 0d, false);
            Expect(sawOut.TotalUnits == 2 && Near(sawOut.TotalValue, 195d), "FIFO: first craft must pay the sequoia lot (got " + sawOut.TotalValue + ")");
            Process(sawIn, sawOut, WoodValueTransform.SawToPlanks, 1, 2, 0d, false);
            Expect(Near(sawOut.TotalValue, 195d + 20d), "FIFO: second craft must pay softwood 2 x $10 (got " + sawOut.TotalValue + ")");

            WoodValueBook pressIn = new WoodValueBook();
            WoodValueBook pressOut = new WoodValueBook();
            List<WoodValueLot> moved = new List<WoodValueLot>();
            sawOut.TakeSlices(2, moved);
            for (int i = 0; i < moved.Count; i++)
            {
                pressIn.Add(moved[i]);
            }

            Process(pressIn, pressOut, WoodValueTransform.PressPaper, 2, 1, 0d, false);
            Expect(Near(pressOut.TotalValue, 195d * PaperPressMargin), "Paper press must pay plank value x1.35 (got " + pressOut.TotalValue + ")");

            WoodValueBook furnIn = new WoodValueBook();
            WoodValueBook furnOut = new WoodValueBook();
            furnIn.Add(WoodValueLot.Create((int)WoodSpeciesId.Ironwood, false, WoodValueStage.Planks, 4, 360d));
            Process(furnIn, furnOut, WoodValueTransform.BuildFurniture, 3, 1, 0d, false);
            Expect(Near(furnOut.TotalValue, 270d * FurnitureWorkshopMargin) && furnIn.TotalUnits == 1 && Near(furnIn.TotalValue, 90d),
                "Furniture workshop must pay plank value x1.75 and keep the remainder (got " + furnOut.TotalValue + ")");

            WoodValueBook shortIn = new WoodValueBook();
            WoodValueBook shortOut = new WoodValueBook();
            Process(shortIn, shortOut, WoodValueTransform.SawToPlanks, 1, 2, 24d, false);
            Expect(Near(shortOut.TotalValue, 24d), "Unseen input must fall back to the recipe value");

            if (errors == 0)
            {
                sb.Insert(0, "[WoodValueLedger] RunSelfTest PASS\n");
            }
            else
            {
                sb.Insert(0, "[WoodValueLedger] RunSelfTest FAIL (" + errors + ")\n");
            }

            report = sb.ToString();
            return errors == 0;
        }

        #endregion
    }
}
