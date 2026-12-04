namespace DeForest.Factory
{
    /// <summary>Conveyor belt roles / speed tiers sold in the industry shop.</summary>
    public enum ConveyorBeltTier
    {
        Standard = 0,
        HighSpeed = 1,
        Splitter = 2,
        Merger = 3,
        Sorter = 4,
        Overflow = 5,
        /// <summary>90° modular curve section (FactoryShopUI belt card).</summary>
        Curve = 6
    }

    /// <summary>Runtime processing state for <see cref="ProcessingMachine"/>.</summary>
    public enum MachineProcessState
    {
        Idle = 0,
        MissingInput = 1,
        Processing = 2,
        OutputFull = 3,
        Overclocked = 4
    }

    /// <summary>Shop catalog categories for industry purchases.</summary>
    public enum FactoryShopCategory
    {
        Machine = 0,
        Belt = 1,
        Upgrade = 2
    }
}
