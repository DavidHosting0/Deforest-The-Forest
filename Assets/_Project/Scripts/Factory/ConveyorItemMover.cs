using UnityEngine;

namespace DeForest.Factory
{
    /// <summary>
    /// Pooled visual proxy for a single factory item traveling on a <see cref="ConveyorLine"/>.
    /// Logic (spacing / jams) lives on the line; this only follows a normalized path progress.
    /// </summary>
    public class ConveyorItemMover : MonoBehaviour
    {
        [SerializeField] private FactoryItemType itemType = FactoryItemType.None;
        [SerializeField] private MeshRenderer meshRenderer;
        [SerializeField] private Transform visualRoot;

        private ConveyorLine _line;
        private float _progress;
        private int _slotIndex = -1;
        private bool _inUse;
        private MaterialPropertyBlock _propertyBlock;

        public FactoryItemType ItemType => itemType;
        public float Progress => _progress;
        public int SlotIndex => _slotIndex;
        public bool InUse => _inUse;
        public ConveyorLine Line => _line;

        public void Bind(ConveyorLine line, FactoryItemType type, float progress, int slotIndex)
        {
            _line = line;
            itemType = type;
            _progress = Mathf.Clamp01(progress);
            _slotIndex = slotIndex;
            _inUse = true;
            gameObject.SetActive(true);
            ApplyCargoShape(type);
            ApplyVisualTint(type);
            SnapToPath();
        }

        public void SetProgress(float progress)
        {
            _progress = Mathf.Clamp01(progress);
            SnapToPath();
        }

        public void SetSlotIndex(int slotIndex) => _slotIndex = slotIndex;

        public void ReleaseToPool()
        {
            _inUse = false;
            _line = null;
            itemType = FactoryItemType.None;
            _progress = 0f;
            _slotIndex = -1;
            gameObject.SetActive(false);
        }

        private void SnapToPath()
        {
            if (_line == null)
            {
                return;
            }

            _line.EvaluatePath(_progress, out Vector3 pos, out Vector3 tangent);
            transform.position = pos;
            if (tangent.sqrMagnitude > 0.0001f)
            {
                transform.rotation = Quaternion.LookRotation(tangent.normalized, Vector3.up);
            }
        }

        /// <summary>
        /// Cargo silhouette refs: conveyor-with-log / conveyor-with-boards.
        /// Logs = long cylinder; boards/planks = flat stack; default = compact crate.
        /// </summary>
        private void ApplyCargoShape(FactoryItemType type)
        {
            Transform root = visualRoot != null ? visualRoot : transform;
            switch (type)
            {
                case FactoryItemType.RawLog:
                case FactoryItemType.DebarkedLog:
                    root.localScale = new Vector3(0.35f, 0.35f, 0.85f);
                    root.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    break;
                case FactoryItemType.Planks:
                case FactoryItemType.Firewood:
                    root.localScale = new Vector3(0.55f, 0.18f, 0.4f);
                    root.localRotation = Quaternion.identity;
                    break;
                case FactoryItemType.WoodChips:
                    root.localScale = new Vector3(0.4f, 0.22f, 0.4f);
                    root.localRotation = Quaternion.identity;
                    break;
                default:
                    root.localScale = new Vector3(0.35f, 0.2f, 0.55f);
                    root.localRotation = Quaternion.identity;
                    break;
            }
        }

        private void ApplyVisualTint(FactoryItemType type)
        {
            if (meshRenderer == null)
            {
                meshRenderer = GetComponentInChildren<MeshRenderer>();
            }

            if (meshRenderer == null || meshRenderer.sharedMaterial == null)
            {
                return;
            }

            Color color;
            switch (type)
            {
                case FactoryItemType.RawLog: color = new Color(0.45f, 0.28f, 0.12f); break;
                case FactoryItemType.DebarkedLog: color = new Color(0.72f, 0.55f, 0.32f); break;
                case FactoryItemType.Firewood: color = new Color(0.55f, 0.35f, 0.18f); break;
                case FactoryItemType.Planks: color = new Color(0.78f, 0.62f, 0.38f); break;
                case FactoryItemType.Paper: color = new Color(0.92f, 0.92f, 0.88f); break;
                case FactoryItemType.Furniture: color = new Color(0.55f, 0.3f, 0.18f); break;
                case FactoryItemType.BioFuel: color = new Color(0.25f, 0.65f, 0.35f); break;
                case FactoryItemType.WoodChips: color = new Color(0.62f, 0.48f, 0.28f); break;
                default: color = Color.gray; break;
            }

            if (_propertyBlock == null)
            {
                _propertyBlock = new MaterialPropertyBlock();
            }

            meshRenderer.GetPropertyBlock(_propertyBlock);
            _propertyBlock.SetColor("_BaseColor", color);
            _propertyBlock.SetColor("_Color", color);
            meshRenderer.SetPropertyBlock(_propertyBlock);
        }
    }
}
