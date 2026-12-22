using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace AiRougue.Core.Data
{
    /// <summary>
    /// 只读配置库：按 ID 索引角色/条目，按层号索引层配置。
    /// </summary>
    public class GameConfigDatabase
    {
        private static readonly IReadOnlyList<ItemDef> EmptyItems = new ItemDef[0];

        private readonly ReadOnlyDictionary<string, CharacterDef> _characters;
        private readonly ReadOnlyDictionary<string, ItemDef> _items;
        private readonly ReadOnlyDictionary<int, FloorDef> _floors;
        private readonly ReadOnlyCollection<CharacterDef> _characterList;
        private readonly ReadOnlyCollection<ItemDef> _itemList;
        private readonly ReadOnlyCollection<FloorDef> _floorList;
        private readonly ReadOnlyDictionary<Rarity, ReadOnlyCollection<ItemDef>> _itemsByRarity;

        public GameConfigDatabase(IList<CharacterDef> characters, IList<ItemDef> items, IList<FloorDef> floors)
        {
            if (characters == null)
            {
                throw new ArgumentNullException("characters");
            }

            if (items == null)
            {
                throw new ArgumentNullException("items");
            }

            if (floors == null)
            {
                throw new ArgumentNullException("floors");
            }

            Dictionary<string, CharacterDef> characterMap = new Dictionary<string, CharacterDef>(StringComparer.Ordinal);
            List<CharacterDef> characterList = new List<CharacterDef>(characters.Count);
            for (int i = 0; i < characters.Count; i++)
            {
                CharacterDef character = characters[i];
                if (character == null)
                {
                    throw new InvalidOperationException("角色配置不能为 null");
                }

                if (string.IsNullOrEmpty(character.Id))
                {
                    throw new InvalidOperationException("角色配置缺少 ID");
                }

                if (characterMap.ContainsKey(character.Id))
                {
                    throw new InvalidOperationException("重复的角色 ID: " + character.Id);
                }

                characterMap.Add(character.Id, character);
                characterList.Add(character);
            }

            Dictionary<string, ItemDef> itemMap = new Dictionary<string, ItemDef>(StringComparer.Ordinal);
            List<ItemDef> itemList = new List<ItemDef>(items.Count);
            Dictionary<Rarity, List<ItemDef>> rarityGroups = new Dictionary<Rarity, List<ItemDef>>();
            for (int i = 0; i < items.Count; i++)
            {
                ItemDef item = items[i];
                if (item == null)
                {
                    throw new InvalidOperationException("条目配置不能为 null");
                }

                if (string.IsNullOrEmpty(item.Id))
                {
                    throw new InvalidOperationException("条目配置缺少 ID");
                }

                if (itemMap.ContainsKey(item.Id))
                {
                    throw new InvalidOperationException("重复的条目 ID: " + item.Id);
                }

                itemMap.Add(item.Id, item);
                itemList.Add(item);

                List<ItemDef> group;
                if (!rarityGroups.TryGetValue(item.Rarity, out group))
                {
                    group = new List<ItemDef>();
                    rarityGroups.Add(item.Rarity, group);
                }

                group.Add(item);
            }

            Dictionary<int, FloorDef> floorMap = new Dictionary<int, FloorDef>();
            List<FloorDef> floorList = new List<FloorDef>(floors.Count);
            for (int i = 0; i < floors.Count; i++)
            {
                FloorDef floor = floors[i];
                if (floor == null)
                {
                    throw new InvalidOperationException("层配置不能为 null");
                }

                if (floorMap.ContainsKey(floor.FloorIndex))
                {
                    throw new InvalidOperationException("重复的层序号: " + floor.FloorIndex);
                }

                floorMap.Add(floor.FloorIndex, floor);
                floorList.Add(floor);
            }

            Dictionary<Rarity, ReadOnlyCollection<ItemDef>> rarityReadOnly = new Dictionary<Rarity, ReadOnlyCollection<ItemDef>>();
            foreach (KeyValuePair<Rarity, List<ItemDef>> pair in rarityGroups)
            {
                rarityReadOnly.Add(pair.Key, pair.Value.AsReadOnly());
            }

            _characters = new ReadOnlyDictionary<string, CharacterDef>(characterMap);
            _items = new ReadOnlyDictionary<string, ItemDef>(itemMap);
            _floors = new ReadOnlyDictionary<int, FloorDef>(floorMap);
            _characterList = characterList.AsReadOnly();
            _itemList = itemList.AsReadOnly();
            _floorList = floorList.AsReadOnly();
            _itemsByRarity = new ReadOnlyDictionary<Rarity, ReadOnlyCollection<ItemDef>>(rarityReadOnly);
        }

        public IReadOnlyDictionary<string, CharacterDef> Characters
        {
            get { return _characters; }
        }

        public IReadOnlyDictionary<string, ItemDef> Items
        {
            get { return _items; }
        }

        public IReadOnlyDictionary<int, FloorDef> Floors
        {
            get { return _floors; }
        }

        public IReadOnlyList<CharacterDef> CharacterList
        {
            get { return _characterList; }
        }

        public IReadOnlyList<ItemDef> ItemList
        {
            get { return _itemList; }
        }

        public IReadOnlyList<FloorDef> FloorList
        {
            get { return _floorList; }
        }

        public bool TryGetCharacter(string id, out CharacterDef character)
        {
            if (id == null)
            {
                character = null;
                return false;
            }

            return _characters.TryGetValue(id, out character);
        }

        public bool TryGetItem(string id, out ItemDef item)
        {
            if (id == null)
            {
                item = null;
                return false;
            }

            return _items.TryGetValue(id, out item);
        }

        public bool TryGetFloor(int floorIndex, out FloorDef floor)
        {
            return _floors.TryGetValue(floorIndex, out floor);
        }

        public IReadOnlyList<ItemDef> GetItemsByRarity(Rarity rarity)
        {
            ReadOnlyCollection<ItemDef> result;
            if (_itemsByRarity.TryGetValue(rarity, out result))
            {
                return result;
            }

            return EmptyItems;
        }
    }
}
