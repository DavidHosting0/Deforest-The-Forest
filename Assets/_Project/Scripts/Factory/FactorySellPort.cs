using UnityEngine;

namespace DeForest.Factory
{
    /// <summary>
    /// Scene marker for a permanent conveyor sell port (starter house rails). <see cref="FactoryManager"/> turns it into a
    /// fixed auto-seller so placed belts whose end reaches the port feed it and the goods are sold for currency.
    /// </summary>
    public class FactorySellPort : MonoBehaviour
    {
        [SerializeField] private string portId = "starter_house_sell_port";
        [SerializeField] private string catalogMachineId = "auto_seller";

        public string PortId => portId;
        public string CatalogMachineId => catalogMachineId;
        public ProcessingMachine Machine { get; private set; }

        public void Bind(ProcessingMachine machine)
        {
            Machine = machine;
        }
    }
}
