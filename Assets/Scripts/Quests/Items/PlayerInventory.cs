using System;
using System.Collections.Generic;
using UnityEngine;

namespace PirateGame.Quests
{
    /// <summary>Minimal inventory + gold wallet for the player. Lives on the Player object.</summary>
    [DefaultExecutionOrder(-250)]
    public class PlayerInventory : MonoBehaviour
    {
        public static PlayerInventory Instance { get; private set; }

        [SerializeField] private int startingGold = 150;

        private readonly Dictionary<ItemDefinition, int> items = new Dictionary<ItemDefinition, int>();

        public int Gold { get; private set; }
        public IReadOnlyDictionary<ItemDefinition, int> Items => items;

        public event Action Changed;
        public event Action<ItemDefinition, int> ItemAdded;
        public event Action<ItemDefinition, int> ItemRemoved;
        public event Action<int> GoldChanged;

        // Saved items whose ItemDefinition isn't loaded in this scene. Kept so they aren't lost.
        private readonly List<ItemStackSave> unresolvedItems = new List<ItemStackSave>();

        private void Awake()
        {
            Instance = this;
            Gold = startingGold;
            RestoreFromSave();

            SaveSystem.BeforeSave += CaptureToSave; // written at torches / boss kills only
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            SaveSystem.BeforeSave -= CaptureToSave;
            // Carry unsaved items across a normal scene change — but not when the player died.
            if (SaveSystem.ShouldCaptureOnUnload) CaptureToSave(SaveSystem.Data);
        }

        // ---- save / load ----------------------------------------------------------------

        private void RestoreFromSave()
        {
            InventorySaveData save = SaveSystem.Data.inventory;
            if (!save.hasData) return;

            Gold = Mathf.Max(0, save.gold);
            items.Clear();
            unresolvedItems.Clear();

            // ItemDefinitions referenced by this scene (pickups, shops, rewards…) are loaded.
            var byId = new Dictionary<string, ItemDefinition>();
            foreach (ItemDefinition def in Resources.FindObjectsOfTypeAll<ItemDefinition>())
                if (def != null && !byId.ContainsKey(def.Id)) byId.Add(def.Id, def);

            foreach (ItemStackSave stack in save.items)
            {
                if (stack == null || string.IsNullOrEmpty(stack.id) || stack.count <= 0) continue;
                if (byId.TryGetValue(stack.id, out ItemDefinition def)) items[def] = def.unique ? 1 : stack.count;
                else unresolvedItems.Add(new ItemStackSave { id = stack.id, count = stack.count });
            }
        }

        private void CaptureToSave(SaveData data)
        {
            InventorySaveData save = data.inventory;
            save.hasData = true;
            save.gold = Gold;
            save.items = new List<ItemStackSave>();
            foreach (var kv in items)
                if (kv.Key != null) save.items.Add(new ItemStackSave { id = kv.Key.Id, count = kv.Value });
            foreach (ItemStackSave stack in unresolvedItems)
                save.items.Add(new ItemStackSave { id = stack.id, count = stack.count });
        }

        public bool Has(ItemDefinition item, int count = 1) => item != null && Count(item) >= count;
        public int Count(ItemDefinition item) => item != null && items.TryGetValue(item, out int c) ? c : 0;

        public void Add(ItemDefinition item, int count = 1)
        {
            if (item == null || count <= 0) return;
            int current = Count(item);
            int next = item.unique ? 1 : current + count;
            if (next == current) return;
            items[item] = next;
            ItemAdded?.Invoke(item, next - current);
            Changed?.Invoke();
        }

        public bool Remove(ItemDefinition item, int count = 1)
        {
            int current = Count(item);
            if (current <= 0) return false;
            int next = Mathf.Max(0, current - count);
            if (next == 0) items.Remove(item); else items[item] = next;
            ItemRemoved?.Invoke(item, current - next);
            Changed?.Invoke();
            return true;
        }

        public void AddGold(int amount)
        {
            if (amount == 0) return;
            Gold = Mathf.Max(0, Gold + amount);
            GoldChanged?.Invoke(Gold);
            Changed?.Invoke();
        }

        public bool TrySpend(int amount)
        {
            if (amount > Gold) return false;
            AddGold(-amount);
            return true;
        }
    }
}
