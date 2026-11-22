using AD3D_StorageSolution.Data;
using Nautilus.Extensions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

#if SN
using static CraftData;
#endif

namespace AD3D_StorageSolution.Runtime
{
    public class ItemAndCount
    {
        public TechType TechType;
        public int Count;
    }

    public class StorageMonitorController : MonoBehaviour
    {
        public GameObject ItemButtonPrefab;
        public Transform InnerPanel;
        public RectTransform InnerPanelRect;

        public List<ItemAndCount> GlobalItemList = new List<ItemAndCount>();

        public int GridX = 3;
        public int GridY = 3;

        private Vector3 stepVector;
        private float panelwidth;
        private Coroutine _scrollCoroutine;
        public float scrollDuration = 0.25f;
        private MonitorSort _sortedBy;

        public void Init(GameObject itemButtonPrefab)
        {
            ItemButtonPrefab = itemButtonPrefab;
            InnerPanel = this.gameObject.transform.SearchChild("InnerPanel");
            InnerPanelRect = InnerPanel.GetComponent<RectTransform>();
        }

        private void OnEnable()
        {
            StorageController.OnStorageChanged += RefreshList;
        }

        private void OnDisable()
        {
            StorageController.OnStorageChanged -= RefreshList;
        }

        private void Start()
        {
            // only the buildable's own: any item parented under it must keep its rigidbody, or it cannot be held or dropped properly
            // once it is taken out
            foreach (var rb in GetComponentsInChildren<Rigidbody>(true))
                if (rb.GetComponentInParent<Pickupable>() == null)
                    Destroy(rb);

            panelwidth = InnerPanelRect.rect.width;
            stepVector = new Vector3(panelwidth / GridX, 0);
            
            var refreshButton = this.gameObject.transform.SearchChild("btnRefresh");
            refreshButton.GetComponent<Button>().onClick.AddListener(() =>
            {
                RefreshList();
            });

            var btnLeft = this.gameObject.transform.SearchChild("btnLeft")?.GetComponent<Button>();
            btnLeft.onClick.AddListener(NextPage);

            var btnRight = this.gameObject.transform.SearchChild("btnRight")?.GetComponent<Button>();
            btnRight.onClick.AddListener(PreviousPage);

            RefreshList();
        }

        private void Update()
        {
            // the sorting was changed in the mod options
            if (Plugin.ModConfig.MonitorSorting != _sortedBy)
                RefreshList();
        }

        private void PreviousPage()
        {
            if (_scrollCoroutine != null) return;

            int totalColumns = Mathf.CeilToInt((float)GlobalItemList.Count / GridY);
            int maxShifts = Mathf.Max(0, totalColumns - GridX);
            float minX = -maxShifts * stepVector.x;

            if (InnerPanelRect.localPosition.x <= minX + 0.01f) return;

            var targetPosition = InnerPanelRect.localPosition - stepVector;
            _scrollCoroutine = StartCoroutine(SmoothScroll(targetPosition));
        }

        private void NextPage()
        {
            if (_scrollCoroutine != null) return;
            if (InnerPanelRect.localPosition.x >= -0.01f) return;
            var targetPosition = InnerPanelRect.localPosition + stepVector;
            _scrollCoroutine = StartCoroutine(SmoothScroll(targetPosition));
        }

        private System.Collections.IEnumerator SmoothScroll(Vector3 targetPosition)
        {
            float elapsedTime = 0f;
            Vector3 startingPosition = InnerPanelRect.localPosition;

            while (elapsedTime < scrollDuration)
            {
                InnerPanelRect.localPosition = Vector3.Lerp(startingPosition, targetPosition, elapsedTime / scrollDuration);
                elapsedTime += Time.deltaTime;
                yield return null;
            }

            InnerPanelRect.localPosition = targetPosition;
            _scrollCoroutine = null;
        }

        public void RefreshList()
        {
            GlobalItemList.Clear();
            var itemCounts = new Dictionary<TechType, int>();
            var storageControllers = FindObjectsOfType<StorageController>();
            
            int totalItems = 0;
            int validStorages = 0;

            foreach (var controller in storageControllers)
            {
                if (controller.container == null) continue;
                
                validStorages++;
                var types = controller.container.GetItemTypes();
                if (types != null)
                {
                    foreach (var techType in types)
                    {
                        int count = controller.container.GetCount(techType);
                        totalItems += count;
                        if (itemCounts.ContainsKey(techType))
                        {
                            itemCounts[techType] += count;
                        }
                        else
                        {
                            itemCounts[techType] = count;
                        }
                    }
                }
            }

            Plugin.Logger.LogInfo($"[StorageMonitorController] RefreshList Complete - Found {validStorages} valid StorageControllers (out of {storageControllers.Length} total components) containing {totalItems} total items.");

            foreach (var kvp in itemCounts)
            {
                GlobalItemList.Add(new ItemAndCount { TechType = kvp.Key, Count = kvp.Value });
            }

            SortItems();

            if (InnerPanel != null)
            {
                foreach (Transform child in InnerPanel)
                {
                    Destroy(child.gameObject);
                }

                foreach (var item in GlobalItemList)
                {
                    var buttonGo = Instantiate(ItemButtonPrefab, InnerPanel, false);
                    
                    var rectTransform = buttonGo.GetComponent<RectTransform>();
                    if (rectTransform != null)
                    {
                        rectTransform.localScale = Vector3.one;
                        rectTransform.localRotation = Quaternion.identity;
                        rectTransform.localPosition = Vector3.zero;
                    }

                    var buttonController = buttonGo.GetComponent<StorageMonitorButtonController>();
                    if (buttonController == null)
                    {
                        buttonController = buttonGo.AddComponent<StorageMonitorButtonController>();
                    }

                    buttonController.Initialize(item, this);
                }

                int totalColumns = Mathf.CeilToInt((float)GlobalItemList.Count / GridY);
                int maxShifts = Mathf.Max(0, totalColumns - GridX);
                float minX = -maxShifts * stepVector.x;

                if (InnerPanelRect.localPosition.x < minX)
                {
                    InnerPanelRect.localPosition = new Vector3(minX, 0, 0);
                }
            }
        }

        // Name and Amount give a fixed order; Off keeps the order the storages were found in
        private void SortItems()
        {
            _sortedBy = Plugin.ModConfig.MonitorSorting;
            if (_sortedBy == MonitorSort.Off)
                return;

            var names = new Dictionary<TechType, string>();
            foreach (var item in GlobalItemList)
                names[item.TechType] = Language.main.Get(item.TechType);

            var byAmount = _sortedBy == MonitorSort.Amount;
            GlobalItemList.Sort((a, b) =>
            {
                if (byAmount && a.Count != b.Count)
                    return b.Count.CompareTo(a.Count);
                var byName = string.Compare(names[a.TechType], names[b.TechType], StringComparison.CurrentCultureIgnoreCase);
                return byName != 0 ? byName : a.TechType.CompareTo(b.TechType);
            });
        }

        // Hands over the stored item itself, so it keeps its state (a battery its charge, food its decay, a tool its
        // battery). Destroying it and spawning a new one of the same type gave back a fresh, fully charged item.
        public void OnItemButtonClicked(ItemAndCount item, Text textComponent)
        {
            if (item.Count <= 0) return;

            var storageControllers = FindObjectsOfType<StorageController>();
            foreach (var controller in storageControllers)
            {
                if (controller.container == null) continue;

                var stored = controller.container.GetItems(item.TechType);
                if (stored == null || stored.Count == 0) continue;

                var inventoryItem = stored[stored.Count - 1];
                if (!Inventory.main.HasRoomFor(inventoryItem.item))
                {
                    ErrorMessage.AddMessage(Language.main.Get("InventoryFull"));
                    return;
                }

                // the game's own move between containers: it takes the item out of the storage first
                if (((IItemsContainer)Inventory.main.container).AddItem(inventoryItem))
                {
                    item.Count--;

                    if (textComponent != null)
                    {
                        textComponent.text = item.Count.ToString();
                    }
                    break;
                }
            }
        }
    }
}
