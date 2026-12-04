using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using DeforestTheForest.Core;
using DeforestTheForest.Player;
using DeforestTheForest.UI;

namespace DeForest.Factory
{
    /// <summary>
    /// Factory place/inventory menu (B). Lists owned unplaced machines/belts; selecting one starts free placement.
    /// Not a second shop — Industry Shop remains buy-only.
    /// </summary>
    public class FactoryInventoryUI : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private FactoryManager factoryManager;
        [SerializeField] private FactoryPlacementController placementController;
        [SerializeField] private FirstPersonController playerController;
        [SerializeField] private FactoryShopUI factoryShopUi;
        [SerializeField] private RainforestIntro rainforestIntro;

        [Header("UI Roots")]
        [SerializeField] private GameObject menuRoot;
        [SerializeField] private Transform rowsContainer;
        [SerializeField] private Button closeButton;
        [SerializeField] private TMP_Text titleText;
        [SerializeField] private TMP_Text hintText;
        [SerializeField] private TMP_Text emptyText;

        [Header("Input")]
        [SerializeField] private KeyCode toggleKey = KeyCode.B;
        [SerializeField] private bool closeOnEscape = true;

        private readonly List<GameObject> _rows = new List<GameObject>(24);
        private bool _isOpen;
        private bool _builtRuntimeUi;

        public bool IsOpen => _isOpen;

        private bool GameplayLive => rainforestIntro == null || rainforestIntro.HandoffComplete;

        private void Awake()
        {
            ResolveRefs();
            if (closeButton != null)
            {
                closeButton.onClick.AddListener(Close);
            }

            if (titleText != null && string.IsNullOrEmpty(titleText.text))
            {
                titleText.text = "Factory Inventory";
            }

            if (hintText != null && string.IsNullOrEmpty(hintText.text))
            {
                hintText.text = "Select to place (Bauhammer) · R/Q rotate · Click/E confirm · Esc cancel · Del/X pick up placed";
            }
        }

        private void OnEnable()
        {
            BindManager(factoryManager);
            if (placementController != null)
            {
                placementController.OnPlacementEnded += HandlePlacementEnded;
            }
        }

        private void OnDisable()
        {
            UnbindManager(factoryManager);
            if (placementController != null)
            {
                placementController.OnPlacementEnded -= HandlePlacementEnded;
            }

            if (_isOpen)
            {
                _isOpen = false;
                ApplyInputLock(false);
            }
        }

        private void OnDestroy()
        {
            if (closeButton != null)
            {
                closeButton.onClick.RemoveListener(Close);
            }
        }

        private void Start()
        {
            EnsureRuntimeUi();
            SetOpen(false);
        }

        private void Update()
        {
            if (!GameplayLive)
            {
                if (_isOpen)
                {
                    SetOpen(false);
                }

                return;
            }

            bool shopOpen = factoryShopUi != null && factoryShopUi.IsOpen;
            bool placing = placementController != null && placementController.IsPlacing;

            if (!shopOpen && !placing && GameInput.GetKeyDown(toggleKey))
            {
                Toggle();
            }

            if (!_isOpen)
            {
                return;
            }

            if (closeOnEscape && GameInput.GetKeyDown(KeyCode.Escape))
            {
                Close();
            }
        }

        public void SetReferences(
            FactoryManager manager,
            FactoryPlacementController placement,
            FirstPersonController controller,
            FactoryShopUI shopUi,
            RainforestIntro intro)
        {
            UnbindManager(factoryManager);
            if (placementController != null)
            {
                placementController.OnPlacementEnded -= HandlePlacementEnded;
            }

            factoryManager = manager;
            placementController = placement;
            playerController = controller;
            factoryShopUi = shopUi;
            rainforestIntro = intro;

            if (isActiveAndEnabled)
            {
                BindManager(factoryManager);
                if (placementController != null)
                {
                    placementController.OnPlacementEnded += HandlePlacementEnded;
                }
            }
        }

        public void Open()
        {
            if (!GameplayLive)
            {
                return;
            }

            if (placementController != null && placementController.IsPlacing)
            {
                placementController.CancelPlacement();
            }

            if (factoryShopUi == null)
            {
                factoryShopUi = FindAnyObjectByType<FactoryShopUI>();
            }

            factoryShopUi?.Close();

            EnsureRuntimeUi();
            RebuildRows();
            SetOpen(true);
        }

        public void Close()
        {
            SetOpen(false);
        }

        public void Toggle()
        {
            if (_isOpen)
            {
                Close();
            }
            else
            {
                Open();
            }
        }

        private void ResolveRefs()
        {
            if (factoryManager == null)
            {
                factoryManager = FindAnyObjectByType<FactoryManager>();
            }

            if (placementController == null)
            {
                placementController = FindAnyObjectByType<FactoryPlacementController>();
            }

            if (playerController == null)
            {
                playerController = FindAnyObjectByType<FirstPersonController>();
            }

            if (placementController == null)
            {
                placementController = gameObject.AddComponent<FactoryPlacementController>();
                Camera cam = playerController != null ? playerController.GetComponentInChildren<Camera>() : Camera.main;
                placementController.SetReferences(factoryManager, playerController, cam, rainforestIntro);
            }

            if (factoryShopUi == null)
            {
                factoryShopUi = FindAnyObjectByType<FactoryShopUI>();
            }

            if (rainforestIntro == null)
            {
                rainforestIntro = FindAnyObjectByType<RainforestIntro>();
            }
        }

        private void SetOpen(bool open)
        {
            if (open && !GameplayLive)
            {
                return;
            }

            _isOpen = open;
            if (menuRoot != null)
            {
                menuRoot.SetActive(open);
            }

            ApplyInputLock(open);
        }

        private void ApplyInputLock(bool menuOpen)
        {
            if (playerController == null)
            {
                return;
            }

            bool shopOpen = factoryShopUi != null && factoryShopUi.IsOpen;
            // Placement keeps look/move free (locked cursor); only menus unlock cursor.
            playerController.SetInputLocked(menuOpen || shopOpen || !GameplayLive);
        }

        private void BindManager(FactoryManager manager)
        {
            if (manager == null)
            {
                return;
            }

            manager.OnInventoryChanged += HandleInventoryChanged;
            manager.OnFactoryStateChanged += HandleInventoryChanged;
        }

        private void UnbindManager(FactoryManager manager)
        {
            if (manager == null)
            {
                return;
            }

            manager.OnInventoryChanged -= HandleInventoryChanged;
            manager.OnFactoryStateChanged -= HandleInventoryChanged;
        }

        private void HandleInventoryChanged()
        {
            if (_isOpen)
            {
                RebuildRows();
            }
        }

        private void HandlePlacementEnded()
        {
            // Placement ends with locked cursor (gameplay). Refresh stock if menu reopened later.
            ApplyInputLock(_isOpen);
        }

        private void RebuildRows()
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i] != null)
                {
                    Destroy(_rows[i]);
                }
            }

            _rows.Clear();

            if (rowsContainer == null || factoryManager == null)
            {
                return;
            }

            IndustryConfigSO config = factoryManager.Config;
            int listed = 0;

            if (config?.Machines != null)
            {
                for (int i = 0; i < config.Machines.Length; i++)
                {
                    FactoryMachineCatalogEntry entry = config.Machines[i];
                    int stock = factoryManager.GetInventoryMachineCount(entry.machineId);
                    if (stock <= 0)
                    {
                        continue;
                    }

                    CreateRow(entry.displayName, "Machine", stock, entry.machineId, isMachine: true);
                    listed++;
                }
            }

            if (config?.Belts != null)
            {
                for (int i = 0; i < config.Belts.Length; i++)
                {
                    FactoryBeltCatalogEntry entry = config.Belts[i];
                    int stock = factoryManager.GetInventoryBeltCount(entry.beltId);
                    if (stock <= 0)
                    {
                        continue;
                    }

                    CreateRow(entry.displayName, "Belt", stock, entry.beltId, isMachine: false);
                    listed++;
                }
            }

            if (emptyText != null)
            {
                emptyText.gameObject.SetActive(listed == 0);
                emptyText.text = "No factory items in stock.\nBuy from Industry Shop, then place here (B).";
            }
        }

        private void CreateRow(string title, string category, int stock, string catalogId, bool isMachine)
        {
            GameObject go = new GameObject($"Inv_{catalogId}", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(rowsContainer, false);
            go.SetActive(true);

            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, 72f);

            Image bg = go.GetComponent<Image>();
            bg.color = new Color(0.05f, 0.09f, 0.07f, 0.92f);
            bg.raycastTarget = true;

            LayoutElement layout = go.GetComponent<LayoutElement>();
            layout.minHeight = 72f;
            layout.preferredHeight = 72f;
            layout.flexibleWidth = 1f;

            TMP_Text nameLabel = CreateLabel(go.transform, "Title", title, 18f, FontStyles.Bold);
            PlaceLabel(nameLabel.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -10f), new Vector2(360f, 28f));

            TMP_Text meta = CreateLabel(go.transform, "Meta", $"{category} · x{stock}", 14f, FontStyles.Normal);
            meta.color = new Color(0.7f, 0.8f, 0.74f, 1f);
            PlaceLabel(meta.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(16f, 12f), new Vector2(280f, 22f));

            GameObject buttonGo = new GameObject("PlaceButton", typeof(RectTransform), typeof(Image), typeof(Button));
            buttonGo.transform.SetParent(go.transform, false);
            RectTransform buyRt = buttonGo.GetComponent<RectTransform>();
            buyRt.anchorMin = new Vector2(1f, 0.5f);
            buyRt.anchorMax = new Vector2(1f, 0.5f);
            buyRt.pivot = new Vector2(1f, 0.5f);
            buyRt.anchoredPosition = new Vector2(-16f, 0f);
            buyRt.sizeDelta = new Vector2(120f, 40f);
            Image buyBg = buttonGo.GetComponent<Image>();
            buyBg.color = new Color(0.32f, 0.87f, 0.54f, 1f);
            Button button = buttonGo.GetComponent<Button>();
            TMP_Text buyLabel = CreateLabel(buttonGo.transform, "Label", "Place", 16f, FontStyles.Bold);
            PlaceLabel(buyLabel.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            buyLabel.alignment = TextAlignmentOptions.Center;
            buyLabel.color = new Color(0.08f, 0.08f, 0.06f, 1f);

            string id = catalogId;
            bool machine = isMachine;
            string display = title;
            button.onClick.AddListener(() => BeginPlace(id, display, machine));

            _rows.Add(go);
        }

        private void BeginPlace(string catalogId, string displayName, bool isMachine)
        {
            if (placementController == null)
            {
                ResolveRefs();
            }

            if (placementController == null)
            {
                return;
            }

            bool started = isMachine
                ? placementController.BeginPlaceMachine(catalogId, displayName)
                : placementController.BeginPlaceBelt(catalogId, displayName);

            if (!started)
            {
                return;
            }

            // Close inventory so the player can look around and place freely.
            SetOpen(false);
        }

        private void EnsureRuntimeUi()
        {
            if (menuRoot != null && rowsContainer != null)
            {
                return;
            }

            if (_builtRuntimeUi)
            {
                return;
            }

            _builtRuntimeUi = true;
            Transform parent = transform;
            Canvas canvas = GetComponentInParent<Canvas>();
            if (canvas != null)
            {
                Transform gameplay = canvas.transform.Find("GameplayGroup");
                parent = gameplay != null ? gameplay : canvas.transform;
            }

            GameObject root = new GameObject("FactoryInventoryPanel", typeof(RectTransform), typeof(Image));
            root.transform.SetParent(parent, false);
            RectTransform rootRt = root.GetComponent<RectTransform>();
            rootRt.anchorMin = new Vector2(0.5f, 0.5f);
            rootRt.anchorMax = new Vector2(0.5f, 0.5f);
            rootRt.pivot = new Vector2(0.5f, 0.5f);
            rootRt.sizeDelta = new Vector2(720f, 560f);
            Image rootBg = root.GetComponent<Image>();
            rootBg.color = new Color(0.038f, 0.064f, 0.054f, 0.96f);
            rootBg.raycastTarget = true;

            titleText = CreateLabel(root.transform, "Title", "Factory Inventory", 30f, FontStyles.Bold);
            PlaceLabel(titleText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -18f), new Vector2(420f, 40f));

            hintText = CreateLabel(root.transform, "Hint", "Select to place (Bauhammer) · R/Q rotate · Click/E confirm · Esc cancel · Del/X pick up placed", 14f, FontStyles.Normal);
            hintText.color = new Color(0.7f, 0.8f, 0.74f, 1f);
            PlaceLabel(hintText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -56f), new Vector2(560f, 28f));

            emptyText = CreateLabel(root.transform, "Empty", "No factory items in stock.", 18f, FontStyles.Normal);
            emptyText.alignment = TextAlignmentOptions.Center;
            emptyText.color = new Color(0.7f, 0.8f, 0.74f, 1f);
            PlaceLabel(emptyText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(480f, 80f));

            GameObject closeGo = new GameObject("CloseButton", typeof(RectTransform), typeof(Image), typeof(Button));
            closeGo.transform.SetParent(root.transform, false);
            RectTransform closeRt = closeGo.GetComponent<RectTransform>();
            closeRt.anchorMin = new Vector2(1f, 1f);
            closeRt.anchorMax = new Vector2(1f, 1f);
            closeRt.pivot = new Vector2(1f, 1f);
            closeRt.anchoredPosition = new Vector2(-16f, -16f);
            closeRt.sizeDelta = new Vector2(48f, 44f);
            closeGo.GetComponent<Image>().color = new Color(0.11f, 0.16f, 0.135f, 0.94f);
            closeButton = closeGo.GetComponent<Button>();
            closeButton.onClick.AddListener(Close);
            TMP_Text closeLabel = CreateLabel(closeGo.transform, "Label", "X", 20f, FontStyles.Bold);
            PlaceLabel(closeLabel.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            closeLabel.alignment = TextAlignmentOptions.Center;

            GameObject listGo = new GameObject("Rows", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            listGo.transform.SetParent(root.transform, false);
            RectTransform listRt = listGo.GetComponent<RectTransform>();
            listRt.anchorMin = Vector2.zero;
            listRt.anchorMax = Vector2.one;
            listRt.offsetMin = new Vector2(24f, 24f);
            listRt.offsetMax = new Vector2(-24f, -96f);
            VerticalLayoutGroup vlg = listGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 8f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            ContentSizeFitter fitter = listGo.GetComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            rowsContainer = listGo.transform;
            menuRoot = root;
            root.SetActive(false);
        }

        private static void PlaceLabel(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 anchoredPos, Vector2 size)
        {
            if (rt == null)
            {
                return;
            }

            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = new Vector2(anchorMin.x < 0.5f ? 0f : (anchorMax.x > 0.5f ? 1f : 0.5f),
                anchorMin.y < 0.5f ? 0f : (anchorMax.y > 0.5f ? 1f : 0.5f));
            if (size == Vector2.zero && anchorMin == Vector2.zero && anchorMax == Vector2.one)
            {
                rt.offsetMin = Vector2.zero;
                rt.offsetMax = Vector2.zero;
            }
            else
            {
                rt.anchoredPosition = anchoredPos;
                rt.sizeDelta = size;
            }
        }

        private static TMP_Text CreateLabel(Transform parent, string name, string text, float size, FontStyles style)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            TextMeshProUGUI label = go.AddComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = size;
            label.fontStyle = style;
            label.color = Color.white;
            return label;
        }
    }
}
