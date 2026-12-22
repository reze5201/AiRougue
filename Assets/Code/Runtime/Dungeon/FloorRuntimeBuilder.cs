using System.Collections.Generic;
using AiRougue.Core.Dungeon;
using AiRougue.Runtime.Assets;
using AiRougue.Runtime.Combat.Bridge;
using AiRougue.Runtime.Combat.Player;
using AiRougue.Runtime.Combat.Projectile;
using UnityEngine;

namespace AiRougue.Runtime.Dungeon
{
    /// <summary>
    /// 元气骑士式 3D 灰盒楼层建造器：按纯 C# FloorMap 在 XZ 平面实例化所有房间、走廊、墙体、门闸与交互台。
    /// </summary>
    public sealed class FloorRuntimeBuilder
    {
        public const float RoomWidth = 16f;
        public const float RoomDepth = 14f;
        public const float GridSpacingX = 24f;
        public const float GridSpacingZ = 22f;
        public const float DoorWidth = 6f;
        public const float WallHeight = 2.2f;
        public const float WallThickness = 1f;

        private readonly Dictionary<string, Material> materialCache = new Dictionary<string, Material>();

        public GameObject BuildFloor(
            FloorMap floorMap,
            CombatBridge bridge,
            ProjectilePool pool,
            PlayerController player,
            AssetCatalog catalog,
            List<DungeonRoomController> outControllers)
        {
            outControllers.Clear();
            int floorIdx = floorMap.FloorDef.FloorIndex;
            GameObject floorRoot = new GameObject("Floor_" + floorIdx + "_" + floorMap.FloorDef.Name);

            Material wallMat = GetMaterial("Wall", new Color(0.40f, 0.43f, 0.48f));
            Material corridorMat = GetMaterial("Corridor", new Color(0.19f, 0.22f, 0.26f));
            Material doorMat = GetMaterial("Door", new Color(0.85f, 0.22f, 0.22f));

            IReadOnlyList<RoomNode> rooms = floorMap.Rooms;
            for (int i = 0; i < rooms.Count; i++)
            {
                RoomNode node = rooms[i];
                Vector3 center = GridToWorld(node.Coord);
                GameObject roomGo = new GameObject("Room_" + node.RoomId + "_" + node.Type);
                roomGo.transform.SetParent(floorRoot.transform, false);
                roomGo.transform.position = center;

                // 优先从 AssetCatalog 查找房间整套美术 Prefab（支持按层主题回退：floor_N_room_type → room_type → 灰盒）
                GameObject customRoomPrefab = TryResolveThemedPrefab(catalog, floorIdx, "room_" + GetRoomTypeKey(node.Type));
                if (customRoomPrefab != null)
                {
                    GameObject roomVisual = Object.Instantiate(customRoomPrefab, roomGo.transform, false);
                    roomVisual.name = "RoomArt_" + node.Type;
                }
                else
                {
                    Material floorMat = GetFloorMaterial(node.Type);
                    CreateBox("Floor", roomGo.transform, new Vector3(0f, -0.5f, 0f), new Vector3(RoomWidth, 1f, RoomDepth), floorMat, false);
                }

                // 四周墙体 + 门口 + 门闸（门闸优先读 AssetCatalog 的 door_barrier Prefab）
                List<GameObject> barriers = new List<GameObject>(4);
                BuildWallsForRoom(roomGo.transform, node, floorIdx, catalog, wallMat, doorMat, barriers);

                // 走廊只在 North / East 方向生成一次，避免重复重叠（优先读 corridor_ns / corridor_ew Prefab）
                if (node.HasConnection(CardinalDirection.North))
                {
                    BuildCorridorNorth(floorRoot.transform, center, floorIdx, catalog, corridorMat, wallMat);
                }

                if (node.HasConnection(CardinalDirection.East))
                {
                    BuildCorridorEast(floorRoot.transform, center, floorIdx, catalog, corridorMat, wallMat);
                }

                // 特殊房间中心交互台（优先读 prop_buff_altar / prop_shop_kiosk / prop_portal Prefab）
                GameObject interactable = BuildCenterInteractable(roomGo.transform, node.Type, floorIdx, catalog);

                // 战斗刷怪点
                List<Vector3> spawns = new List<Vector3>
                {
                    center + new Vector3(-4.8f, 0f, 3.8f),
                    center + new Vector3(0f, 0f, 4.2f),
                    center + new Vector3(4.8f, 0f, 3.8f),
                    center + new Vector3(-4.8f, 0f, -3.5f),
                    center + new Vector3(4.8f, 0f, -3.5f),
                    center + new Vector3(0f, 0f, 0f)
                };

                // 略微内缩的进房触发区（走过门口 1.2m 才触发锁门，避免在走廊边缘被卡在门外）
                Rect bounds = new Rect(
                    center.x - (RoomWidth * 0.5f - 1.2f),
                    center.z - (RoomDepth * 0.5f - 1.2f),
                    RoomWidth - 2.4f,
                    RoomDepth - 2.4f);

                DungeonRoomController ctrl = roomGo.AddComponent<DungeonRoomController>();
                ctrl.Setup(node, floorMap.FloorDef, center, bounds, barriers, spawns, interactable, bridge, pool, player, catalog);
                outControllers.Add(ctrl);
            }

            return floorRoot;
        }

        public static Vector3 GridToWorld(GridCoord coord)
        {
            return new Vector3(coord.X * GridSpacingX, 0f, coord.Y * GridSpacingZ);
        }

        private void BuildWallsForRoom(
            Transform parent,
            RoomNode node,
            int floorIdx,
            AssetCatalog catalog,
            Material wallMat,
            Material doorMat,
            List<GameObject> barriers)
        {
            float halfW = RoomWidth * 0.5f;
            float halfD = RoomDepth * 0.5f;
            float sideSegX = (RoomWidth - DoorWidth) * 0.5f;
            float sideSegZ = (RoomDepth - DoorWidth) * 0.5f;
            float wallY = WallHeight * 0.5f;

            // North (+Z)
            if (node.HasConnection(CardinalDirection.North))
            {
                CreateBox("Wall_NorthLeft", parent, new Vector3(-(DoorWidth * 0.5f + sideSegX * 0.5f), wallY, halfD + WallThickness * 0.5f), new Vector3(sideSegX + WallThickness, WallHeight, WallThickness), wallMat, true);
                CreateBox("Wall_NorthRight", parent, new Vector3(DoorWidth * 0.5f + sideSegX * 0.5f, wallY, halfD + WallThickness * 0.5f), new Vector3(sideSegX + WallThickness, WallHeight, WallThickness), wallMat, true);
                barriers.Add(CreateDoorBarrier("Wall_DoorNorth", parent, new Vector3(0f, wallY, halfD + WallThickness * 0.5f), new Vector3(DoorWidth, WallHeight, 0.7f), Quaternion.identity, floorIdx, catalog, doorMat));
            }
            else
            {
                CreateBox("Wall_North", parent, new Vector3(0f, wallY, halfD + WallThickness * 0.5f), new Vector3(RoomWidth + WallThickness * 2f, WallHeight, WallThickness), wallMat, true);
            }

            // South (-Z)
            if (node.HasConnection(CardinalDirection.South))
            {
                CreateBox("Wall_SouthLeft", parent, new Vector3(-(DoorWidth * 0.5f + sideSegX * 0.5f), wallY, -(halfD + WallThickness * 0.5f)), new Vector3(sideSegX + WallThickness, WallHeight, WallThickness), wallMat, true);
                CreateBox("Wall_SouthRight", parent, new Vector3(DoorWidth * 0.5f + sideSegX * 0.5f, wallY, -(halfD + WallThickness * 0.5f)), new Vector3(sideSegX + WallThickness, WallHeight, WallThickness), wallMat, true);
                barriers.Add(CreateDoorBarrier("Wall_DoorSouth", parent, new Vector3(0f, wallY, -(halfD + WallThickness * 0.5f)), new Vector3(DoorWidth, WallHeight, 0.7f), Quaternion.identity, floorIdx, catalog, doorMat));
            }
            else
            {
                CreateBox("Wall_South", parent, new Vector3(0f, wallY, -(halfD + WallThickness * 0.5f)), new Vector3(RoomWidth + WallThickness * 2f, WallHeight, WallThickness), wallMat, true);
            }

            // East (+X)
            if (node.HasConnection(CardinalDirection.East))
            {
                CreateBox("Wall_EastTop", parent, new Vector3(halfW + WallThickness * 0.5f, wallY, DoorWidth * 0.5f + sideSegZ * 0.5f), new Vector3(WallThickness, WallHeight, sideSegZ + WallThickness), wallMat, true);
                CreateBox("Wall_EastBottom", parent, new Vector3(halfW + WallThickness * 0.5f, wallY, -(DoorWidth * 0.5f + sideSegZ * 0.5f)), new Vector3(WallThickness, WallHeight, sideSegZ + WallThickness), wallMat, true);
                barriers.Add(CreateDoorBarrier("Wall_DoorEast", parent, new Vector3(halfW + WallThickness * 0.5f, wallY, 0f), new Vector3(0.7f, WallHeight, DoorWidth), Quaternion.Euler(0f, 90f, 0f), floorIdx, catalog, doorMat));
            }
            else
            {
                CreateBox("Wall_East", parent, new Vector3(halfW + WallThickness * 0.5f, wallY, 0f), new Vector3(WallThickness, WallHeight, RoomDepth + WallThickness * 2f), wallMat, true);
            }

            // West (-X)
            if (node.HasConnection(CardinalDirection.West))
            {
                CreateBox("Wall_WestTop", parent, new Vector3(-(halfW + WallThickness * 0.5f), wallY, DoorWidth * 0.5f + sideSegZ * 0.5f), new Vector3(WallThickness, WallHeight, sideSegZ + WallThickness), wallMat, true);
                CreateBox("Wall_WestBottom", parent, new Vector3(-(halfW + WallThickness * 0.5f), wallY, -(DoorWidth * 0.5f + sideSegZ * 0.5f)), new Vector3(WallThickness, WallHeight, sideSegZ + WallThickness), wallMat, true);
                barriers.Add(CreateDoorBarrier("Wall_DoorWest", parent, new Vector3(-(halfW + WallThickness * 0.5f), wallY, 0f), new Vector3(0.7f, WallHeight, DoorWidth), Quaternion.Euler(0f, 90f, 0f), floorIdx, catalog, doorMat));
            }
            else
            {
                CreateBox("Wall_West", parent, new Vector3(-(halfW + WallThickness * 0.5f), wallY, 0f), new Vector3(WallThickness, WallHeight, RoomDepth + WallThickness * 2f), wallMat, true);
            }
        }

        private GameObject CreateDoorBarrier(
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 fallbackScale,
            Quaternion prefabRot,
            int floorIdx,
            AssetCatalog catalog,
            Material fallbackMat)
        {
            GameObject prefab = TryResolveThemedPrefab(catalog, floorIdx, "door_barrier");
            if (prefab != null)
            {
                GameObject instance = Object.Instantiate(prefab, parent, false);
                instance.name = name;
                instance.transform.localPosition = new Vector3(localPos.x, 0f, localPos.z);
                instance.transform.localRotation = prefabRot;
                return instance;
            }

            return CreateBox(name, parent, localPos, fallbackScale, fallbackMat, true);
        }

        private void BuildCorridorNorth(Transform parent, Vector3 roomCenter, int floorIdx, AssetCatalog catalog, Material floorMat, Material wallMat)
        {
            float corridorLen = GridSpacingZ - RoomDepth;
            Vector3 mid = roomCenter + new Vector3(0f, 0f, RoomDepth * 0.5f + corridorLen * 0.5f);
            float wallY = WallHeight * 0.5f;

            GameObject prefab = TryResolveThemedPrefab(catalog, floorIdx, "corridor_ns");
            if (prefab != null)
            {
                GameObject go = Object.Instantiate(prefab, parent, false);
                go.name = "Corridor_N_Art";
                go.transform.position = mid;
            }
            else
            {
                CreateBox("Corridor_N_Floor", parent, new Vector3(mid.x, -0.5f, mid.z), new Vector3(DoorWidth, 1f, corridorLen + 0.2f), floorMat, false);
            }

            CreateBox("Wall_Corridor_NW", parent, new Vector3(mid.x - (DoorWidth * 0.5f + WallThickness * 0.5f), wallY, mid.z), new Vector3(WallThickness, WallHeight, corridorLen), wallMat, true);
            CreateBox("Wall_Corridor_NE", parent, new Vector3(mid.x + (DoorWidth * 0.5f + WallThickness * 0.5f), wallY, mid.z), new Vector3(WallThickness, WallHeight, corridorLen), wallMat, true);
        }

        private void BuildCorridorEast(Transform parent, Vector3 roomCenter, int floorIdx, AssetCatalog catalog, Material floorMat, Material wallMat)
        {
            float corridorLen = GridSpacingX - RoomWidth;
            Vector3 mid = roomCenter + new Vector3(RoomWidth * 0.5f + corridorLen * 0.5f, 0f, 0f);
            float wallY = WallHeight * 0.5f;

            GameObject prefab = TryResolveThemedPrefab(catalog, floorIdx, "corridor_ew");
            if (prefab != null)
            {
                GameObject go = Object.Instantiate(prefab, parent, false);
                go.name = "Corridor_E_Art";
                go.transform.position = mid;
            }
            else
            {
                CreateBox("Corridor_E_Floor", parent, new Vector3(mid.x, -0.5f, mid.z), new Vector3(corridorLen + 0.2f, 1f, DoorWidth), floorMat, false);
            }

            CreateBox("Wall_Corridor_EN", parent, new Vector3(mid.x, wallY, mid.z + (DoorWidth * 0.5f + WallThickness * 0.5f)), new Vector3(corridorLen, WallHeight, WallThickness), wallMat, true);
            CreateBox("Wall_Corridor_ES", parent, new Vector3(mid.x, wallY, mid.z - (DoorWidth * 0.5f + WallThickness * 0.5f)), new Vector3(corridorLen, WallHeight, WallThickness), wallMat, true);
        }

        private GameObject BuildCenterInteractable(Transform parent, RoomType type, int floorIdx, AssetCatalog catalog)
        {
            if (type == RoomType.BuffReward)
            {
                GameObject prefab = TryResolveThemedPrefab(catalog, floorIdx, "prop_buff_altar");
                if (prefab != null)
                {
                    GameObject go = Object.Instantiate(prefab, parent, false);
                    go.name = "BuffAltar";
                    return go;
                }

                return CreateBox("BuffAltar", parent, new Vector3(0f, 0.75f, 0f), new Vector3(1.4f, 1.5f, 1.4f), GetMaterial("Altar", new Color(0.95f, 0.76f, 0.20f)), false);
            }

            if (type == RoomType.Shop)
            {
                GameObject prefab = TryResolveThemedPrefab(catalog, floorIdx, "prop_shop_kiosk");
                if (prefab != null)
                {
                    GameObject go = Object.Instantiate(prefab, parent, false);
                    go.name = "ShopKiosk";
                    return go;
                }

                return CreateBox("ShopKiosk", parent, new Vector3(0f, 0.65f, 0f), new Vector3(2.2f, 1.3f, 1.2f), GetMaterial("Shop", new Color(0.20f, 0.80f, 0.45f)), false);
            }

            if (type == RoomType.Boss)
            {
                GameObject prefab = TryResolveThemedPrefab(catalog, floorIdx, "prop_portal");
                if (prefab != null)
                {
                    GameObject go = Object.Instantiate(prefab, parent, false);
                    go.name = "NextFloorPortal";
                    go.transform.localPosition = new Vector3(0f, 0f, 2.2f);
                    return go;
                }

                return CreateBox("NextFloorPortal", parent, new Vector3(0f, 0.25f, 2.2f), new Vector3(2.4f, 0.5f, 2.4f), GetMaterial("Portal", new Color(0.20f, 0.85f, 1.0f)), false);
            }

            return null;
        }

        private static GameObject TryResolveThemedPrefab(AssetCatalog catalog, int floorIdx, string baseId)
        {
            if (catalog == null || string.IsNullOrEmpty(baseId))
            {
                return null;
            }

            GameObject prefab;
            if (catalog.TryGetPrefab("floor_" + floorIdx + "_" + baseId, out prefab))
            {
                return prefab;
            }

            if (catalog.TryGetPrefab(baseId, out prefab))
            {
                return prefab;
            }

            return null;
        }

        private static string GetRoomTypeKey(RoomType type)
        {
            switch (type)
            {
                case RoomType.Start: return "start";
                case RoomType.BuffReward: return "buff";
                case RoomType.Shop: return "shop";
                case RoomType.Boss: return "boss";
                default: return "combat";
            }
        }

        private Material GetFloorMaterial(RoomType type)
        {
            switch (type)
            {
                case RoomType.Start: return GetMaterial("FloorStart", new Color(0.22f, 0.28f, 0.36f));
                case RoomType.BuffReward: return GetMaterial("FloorBuff", new Color(0.32f, 0.29f, 0.20f));
                case RoomType.Shop: return GetMaterial("FloorShop", new Color(0.19f, 0.30f, 0.25f));
                case RoomType.Boss: return GetMaterial("FloorBoss", new Color(0.34f, 0.19f, 0.21f));
                default: return GetMaterial("FloorCombat", new Color(0.24f, 0.27f, 0.31f));
            }
        }

        private Material GetMaterial(string key, Color color)
        {
            Material mat;
            if (materialCache.TryGetValue(key, out mat) && mat != null)
            {
                return mat;
            }

            Shader shader = Shader.Find("Standard");
            mat = new Material(shader);
            mat.color = color;
            materialCache[key] = mat;
            return mat;
        }

        private static GameObject CreateBox(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;

            if (!keepCollider)
            {
                Collider col = go.GetComponent<Collider>();
                if (col != null)
                {
                    Object.Destroy(col);
                }
            }

            Renderer r = go.GetComponent<Renderer>();
            if (r != null && mat != null)
            {
                r.sharedMaterial = mat;
            }

            return go;
        }
    }
}
