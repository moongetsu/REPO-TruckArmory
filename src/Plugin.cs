#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace TruckArmory;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public class Plugin : BaseUnityPlugin
{
    public const string PluginGuid = "com.moongetsu.truckarmory";
    public const string PluginName = "TruckArmory";
    public const string PluginVersion = "1.0.0";

    internal static ManualLogSource Log = null!;
    internal static Plugin Instance = null!;

    // [General]
    internal static ConfigEntry<bool> EnableMod = null!;
    internal static ConfigEntry<bool> ShowRackModel = null!;
    internal static ConfigEntry<bool> AutoOrganizeOnStart = null!;
    internal static ConfigEntry<bool> EnableReturnToRack = null!;
    internal static ConfigEntry<bool> StackDuplicates = null!;
    internal static ConfigEntry<bool> HideBatteryWhileRacked = null!;
    internal static ConfigEntry<float> ReturnSnapDistance = null!;
    internal static ConfigEntry<float> DefaultRackScale = null!;

    // [Hotkeys]
    internal static ConfigEntry<bool> EnableLayoutHotkeys = null!;
    internal static ConfigEntry<KeyCode> SpawnRackKey = null!;
    internal static ConfigEntry<KeyCode> MoveNearestKey = null!;
    internal static ConfigEntry<KeyCode> RotateNearestKey = null!;
    internal static ConfigEntry<KeyCode> RemoveNearestKey = null!;
    internal static ConfigEntry<KeyCode> ReorganizeNowKey = null!;

    private Harmony? _harmony;

    private void Awake()
    {
        Instance = this;
        Log = Logger;

        // [General]
        EnableMod = Config.Bind("General", "EnableMod", true, "Master switch for TruckArmory.");
        ShowRackModel = Config.Bind("General", "ShowRackModel", true, "Show the 3D wall-mounted pegboard models inside the truck.");
        AutoOrganizeOnStart = Config.Bind("General", "AutoOrganizeOnStart", true, "Automatically hang purchased weapons and equipment onto the wall racks when a level starts.");
        EnableReturnToRack = Config.Bind("General", "EnableReturnToRack", true, "Snap items back onto empty/matching rack hooks when released near a pegboard.");
        StackDuplicates = Config.Bind("General", "StackDuplicates", true, "Stack identical items neatly on the same hook/shelf slot (up to 6 on hooks, 10 on shelf).");
        HideBatteryWhileRacked = Config.Bind("General", "HideBatteryWhileRacked", true, "Hide floating battery/energy bars on items while they are hanging on the armory racks (reappears immediately when grabbed).");
        ReturnSnapDistance = Config.Bind("General", "ReturnSnapDistance", 0.42f, new ConfigDescription("Distance (meters) from an empty/matching rack slot at which a released item snaps onto it.", new AcceptableValueRange<float>(0.15f, 1.0f)));
        DefaultRackScale = Config.Bind("General", "DefaultRackScale", 1.0f, new ConfigDescription("Default scale for newly spawned racks.", new AcceptableValueRange<float>(0.5f, 1.6f)));

        // [Hotkeys]
        EnableLayoutHotkeys = Config.Bind("Hotkeys", "EnableLayoutHotkeys", false, "Enable rack layout builder hotkeys (F8 spawn, F7 move nearest, F9 rotate nearest, F10 remove nearest, F6 reorganize, F11 test arsenal).");
        SpawnRackKey = Config.Bind("Hotkeys", "SpawnRackKey", KeyCode.F8, "Aim at a wall in the truck and press to SPAWN a new rack there (auto-saves layout).");
        MoveNearestKey = Config.Bind("Hotkeys", "MoveNearestKey", KeyCode.F7, "Aim at a wall and press to MOVE the nearest rack there (auto-saves layout).");
        RotateNearestKey = Config.Bind("Hotkeys", "RotateNearestKey", KeyCode.F9, "Rotate nearest rack +15 deg (Shift+F9 = -15 deg, Ctrl+F9 = snap to 90 deg).");
        RemoveNearestKey = Config.Bind("Hotkeys", "RemoveNearestKey", KeyCode.F10, "Remove the nearest rack within 3.5m (auto-saves layout).");
        ReorganizeNowKey = Config.Bind("Hotkeys", "ReorganizeNowKey", KeyCode.F6, "Re-hang all loose truck items across all placed racks immediately.");

        EnableMod.SettingChanged += (_, _) =>
        {
            if (!EnableMod.Value) ArmoryManager.Cleanup();
            else ArmoryManager.OnLevelReady();
        };

        _harmony = new Harmony(PluginGuid);
        _harmony.PatchAll();

        var mgrGo = new GameObject("TruckArmory_Manager");
        DontDestroyOnLoad(mgrGo);
        mgrGo.AddComponent<ArmoryManager>();

        Log.LogInfo($"{PluginName} v{PluginVersion} loaded!");
    }

    private void OnDestroy()
    {
        _harmony?.UnpatchSelf();
    }
}

[HarmonyPatch]
internal static class LifecyclePatches
{
    [HarmonyPatch(typeof(SemiFunc), nameof(SemiFunc.OnLevelGenDone))]
    [HarmonyPostfix]
    private static void OnLevelGenDonePostfix()
    {
        ArmoryManager.OnLevelReady();
    }

    [HarmonyPatch(typeof(RunManager), nameof(RunManager.LeaveToMainMenu))]
    [HarmonyPostfix]
    private static void OnLeaveToMainMenuPostfix()
    {
        ArmoryManager.Cleanup();
    }

    [HarmonyPatch(typeof(TruckScreenText), nameof(TruckScreenText.OutroStart))]
    [HarmonyPostfix]
    private static void OnOutroStartPostfix()
    {
        ArmoryManager.ReleaseAllForOutro();
    }
}

[Serializable]
public class RackPlacementData
{
    public float x;
    public float y;
    public float z;
    public float rotY;
    public float scale = 1f;
}

[Serializable]
public class RackLayoutFile
{
    public List<RackPlacementData> Racks = new();
}

internal enum RackCategory
{
    None,
    Weapon,
    Tech,
    Shelf
}

internal class RackSlot
{
    public RackCategory Category;
    public Transform BayTransform = null!;
    public Vector3 LocalPos;
    public Quaternion LocalRot;
    public string? ItemKey;
    public readonly List<PhysGrabObject> Stack = new();

    public int MaxStack => Plugin.StackDuplicates.Value ? (Category == RackCategory.Shelf ? 10 : 6) : 1;
    public bool IsEmpty => Stack.Count == 0;
    public bool CanAccept(string key) => Stack.Count == 0 || (Plugin.StackDuplicates.Value && ItemKey == key && Stack.Count < MaxStack);

    public Vector3 GetSlotWorldPos(int stackIndex)
    {
        Vector3 offset = Category == RackCategory.Shelf
            ? new Vector3(0f, 0.035f * stackIndex, 0.025f * stackIndex)
            : new Vector3(0f, 0f, 0.045f * stackIndex);
        return BayTransform.TransformPoint(LocalPos + offset);
    }

    public Quaternion GetSlotWorldRot() => BayTransform.rotation * LocalRot;
}

internal class RackBay
{
    public GameObject Go = null!;
    public RackPlacementData Data = null!;
    public readonly List<RackSlot> Slots = new();
}

internal class ArmoryManager : MonoBehaviour
{
    private static ArmoryManager? _instance;

    private Transform? _anchorTransform;
    private readonly List<RackBay> _bays = new();
    private readonly Dictionary<PhysGrabObject, float> _recentlyReleased = new();
    private readonly List<GameObject> _devSpawnedItems = new();
    private readonly HashSet<PhysGrabObject> _clientHiddenBatteries = new();
    private float _snapScanTimer;
    private float _clientBatteryTimer;

    private static string LayoutFilePath => Path.Combine(Paths.ConfigPath, "truck_armory_layout.json");

    private void Awake()
    {
        _instance = this;
    }

    private void OnDestroy()
    {
        CleanupInternal();
        if (_instance == this) _instance = null;
    }

    public static bool IsAllowedScene()
    {
        try { return !SemiFunc.RunIsArena(); }
        catch { return true; }
    }

    public static void OnLevelReady() => _instance?.SpawnLayoutAndOrganize();
    public static void Cleanup() => _instance?.CleanupInternal();
    public static void ReleaseAllForOutro() => _instance?.ReleaseAllItemsInternal();

    private void ReleaseAllItemsInternal()
    {
        foreach (var slot in AllSlots())
        {
            foreach (var pgo in slot.Stack)
            {
                if (pgo != null)
                {
                    if (SemiFunc.IsMasterClientOrSingleplayer()) pgo.OverrideKinematic(0f);
                    SetBatteryVisualVisible(pgo, true);
                }
            }
            slot.Stack.Clear();
            slot.ItemKey = null;
        }
    }

    private void CleanupInternal()
    {
        StopAllCoroutines();
        foreach (var slot in AllSlots())
        {
            foreach (var pgo in slot.Stack)
            {
                if (pgo != null)
                {
                    if (SemiFunc.IsMasterClientOrSingleplayer()) pgo.OverrideKinematic(0f);
                    SetBatteryVisualVisible(pgo, true);
                }
            }
        }
        foreach (var pgo in _clientHiddenBatteries)
            if (pgo != null) SetBatteryVisualVisible(pgo, true);
        _clientHiddenBatteries.Clear();

        foreach (var bay in _bays)
        {
            if (bay.Go != null) Destroy(bay.Go);
        }
        foreach (var go in _devSpawnedItems)
            if (go != null) Destroy(go);
        _devSpawnedItems.Clear();
        _bays.Clear();
        _recentlyReleased.Clear();
        _anchorTransform = null;
    }

    private RackLayoutFile LoadLayout()
    {
        try
        {
            if (File.Exists(LayoutFilePath))
            {
                string json = File.ReadAllText(LayoutFilePath);
                var loaded = JsonUtility.FromJson<RackLayoutFile>(json);
                if (loaded != null && loaded.Racks != null && loaded.Racks.Count > 0)
                    return loaded;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to load layout file: {ex.Message}");
        }

        // Default symmetric 2x2 armory walls on BOTH sides of the truck (8 racks total, pulled 0.12m off wall to prevent clipping)
        var def = new RackLayoutFile();
        float[] xs = { 4.20f, 6.48f };
        float[] ys = { -1.12f, 0.08f };
        foreach (float x in xs)
        {
            foreach (float y in ys)
            {
                // Side A (+Z wall, facing inward at 180 deg)
                def.Racks.Add(new RackPlacementData { x = x, y = y, z = 2.10f, rotY = 180f, scale = 1f });
                // Side B (-Z wall, mirrored facing inward at 0 deg)
                def.Racks.Add(new RackPlacementData { x = x, y = y, z = -2.10f, rotY = 0f, scale = 1f });
            }
        }
        return def;
    }

    private void SaveLayout()
    {
        try
        {
            var file = new RackLayoutFile();
            foreach (var b in _bays)
                file.Racks.Add(b.Data);
            File.WriteAllText(LayoutFilePath, JsonUtility.ToJson(file, true));
            Plugin.Log.LogInfo($"[Layout] Saved {file.Racks.Count} rack(s) to {LayoutFilePath}");
        }
        catch (Exception ex)
        {
            Plugin.Log.LogWarning($"Failed to save layout file: {ex.Message}");
        }
    }

    private void SpawnLayoutAndOrganize()
    {
        CleanupInternal();
        if (!Plugin.EnableMod.Value || !IsAllowedScene()) return;

        Transform? anchor = TruckSafetySpawnPoint.instance != null
            ? TruckSafetySpawnPoint.instance.transform
            : (TruckHealer.instance != null ? TruckHealer.instance.transform : null);
        if (anchor == null) return;
        _anchorTransform = anchor;

        var layout = LoadLayout();
        foreach (var data in layout.Racks)
            SpawnBay(data);

        Plugin.Log.LogInfo($"Spawned {_bays.Count} TruckArmory rack(s) anchored to '{anchor.name}'.");

        if (Plugin.AutoOrganizeOnStart.Value && SemiFunc.IsMasterClientOrSingleplayer() && !SemiFunc.RunIsShop())
            StartCoroutine(DelayedOrganizeCoroutine());
    }

    private RackBay SpawnBay(RackPlacementData data)
    {
        string name = $"TruckArmoryBay_{_bays.Count + 1}";
        GameObject go = Plugin.ShowRackModel.Value
            ? (ObjModelLoader.LoadEmbeddedRack(name) ?? new GameObject(name))
            : new GameObject(name);

        go.transform.SetParent(_anchorTransform, false);
        ApplyBayTransform(go.transform, data);

        var bay = new RackBay { Go = go, Data = data };
        BuildSlotsForBay(bay);
        _bays.Add(bay);
        return bay;
    }

    private static void ApplyBayTransform(Transform t, RackPlacementData d)
    {
        t.localPosition = new Vector3(d.x, d.y, d.z);
        t.localRotation = Quaternion.Euler(0f, d.rotY, 0f);
        t.localScale = Vector3.one * Mathf.Clamp(d.scale <= 0.01f ? 1f : d.scale, 0.4f, 2f);
    }

    private static void BuildSlotsForBay(RackBay bay)
    {
        Transform bayTf = bay.Go.transform;

        // Weapons: 3 horizontal rows centered on left half
        float[] weaponYs = { 1.04f, 0.84f, 0.64f };
        foreach (float y in weaponYs)
        {
            bay.Slots.Add(new RackSlot
            {
                Category = RackCategory.Weapon,
                BayTransform = bayTf,
                LocalPos = new Vector3(0.54f, y, 0.14f),
                LocalRot = Quaternion.Euler(0f, 90f, 0f)
            });
        }

        // Tech & Utility: 3x2 on right half
        float[] techXs = { -0.24f, -0.56f, -0.88f };
        float[] techYs = { 0.96f, 0.64f };
        foreach (float y in techYs)
        {
            foreach (float x in techXs)
            {
                bay.Slots.Add(new RackSlot
                {
                    Category = RackCategory.Tech,
                    BayTransform = bayTf,
                    LocalPos = new Vector3(x, y, 0.14f),
                    LocalRot = Quaternion.identity
                });
            }
        }

        // Lower Shelf: 7 spacious spots
        for (int i = 0; i < 7; i++)
        {
            float x = Mathf.Lerp(0.88f, -0.88f, i / 6f);
            bay.Slots.Add(new RackSlot
            {
                Category = RackCategory.Shelf,
                BayTransform = bayTf,
                LocalPos = new Vector3(x, 0.42f, 0.16f),
                LocalRot = Quaternion.identity
            });
        }
    }

    private IEnumerator DelayedOrganizeCoroutine()
    {
        yield return new WaitForSeconds(1.2f);
        OrganizeTruckItems();
    }

    private static bool IsRackableVolume(Item item)
    {
        int v = (int)item.itemVolume;
        // Allow small(0), medium(1), power_crystal(4), healthPack(7). Exclude large(2), large_wide(3), large_high(5), large_plus(8), vehicle(9).
        return v == 0 || v == 1 || v == 4 || v == 7;
    }

    private static RackCategory ClassifyItem(ItemAttributes attrs)
    {
        if (attrs == null || attrs.item == null) return RackCategory.None;
        return ClassifyItemDef(attrs.item);
    }

    private static RackCategory ClassifyItemDef(Item item)
    {
        if (item == null || !IsRackableVolume(item)) return RackCategory.None;
        switch (item.itemType)
        {
            case SemiFunc.itemType.gun:
            case SemiFunc.itemType.melee:
                return RackCategory.Weapon;
            case SemiFunc.itemType.drone:
            case SemiFunc.itemType.orb:
            case SemiFunc.itemType.tracker:
            case SemiFunc.itemType.tool:
                return RackCategory.Tech;
            case SemiFunc.itemType.grenade:
            case SemiFunc.itemType.mine:
            case SemiFunc.itemType.healthPack:
            case SemiFunc.itemType.power_crystal:
                return RackCategory.Shelf;
            default:
                string tName = item.itemType.ToString().ToLowerInvariant();
                if (tName.Contains("launcher")) return RackCategory.Weapon;
                return RackCategory.None;
        }
    }

    private static string GetItemKey(ItemAttributes attrs)
    {
        if (attrs.item != null && !string.IsNullOrEmpty(attrs.item.itemName))
            return attrs.item.itemName;
        return attrs.item != null ? attrs.item.name : attrs.gameObject.name;
    }

    private IEnumerable<RackSlot> AllSlots()
    {
        foreach (var b in _bays)
            foreach (var s in b.Slots)
                yield return s;
    }

    private void OrganizeTruckItems()
    {
        if (_anchorTransform == null || _bays.Count == 0 || !SemiFunc.IsMasterClientOrSingleplayer() || SemiFunc.RunIsShop()) return;

        int racked = 0;
        foreach (var attrs in FindObjectsOfType<ItemAttributes>())
        {
            if (attrs == null) continue;
            RackCategory cat = ClassifyItem(attrs);
            if (cat == RackCategory.None) continue;

            var pgo = attrs.GetComponent<PhysGrabObject>();
            if (pgo == null || pgo.grabbed || IsAlreadyRacked(pgo)) continue;
            if (Vector3.Distance(pgo.transform.position, _anchorTransform.position) > 9.5f) continue;

            string key = GetItemKey(attrs);
            var slot = FindSlotForItem(cat, key);
            if (slot == null) continue;

            RackItemIntoSlot(pgo, key, slot, playSound: false);
            racked++;
        }

        if (racked > 0)
            Plugin.Log.LogInfo($"Organized {racked} truck items across {_bays.Count} rack(s).");
    }

    private bool IsAlreadyRacked(PhysGrabObject pgo)
    {
        foreach (var s in AllSlots())
            if (s.Stack.Contains(pgo)) return true;
        return false;
    }

    private RackSlot? FindSlotForItem(RackCategory preferred, string key)
    {
        // Priority 1: empty slot in preferred category across all racks
        foreach (var s in AllSlots())
            if (s.IsEmpty && s.Category == preferred) return s;
        // Priority 2: any empty slot across all racks
        foreach (var s in AllSlots())
            if (s.IsEmpty) return s;
        // Priority 3: only stack duplicates once all empty slots are full
        if (Plugin.StackDuplicates.Value)
        {
            foreach (var s in AllSlots())
                if (!s.IsEmpty && s.CanAccept(key)) return s;
        }
        return null;
    }

    private static void SetBatteryVisualVisible(PhysGrabObject pgo, bool visible)
    {
        var bvl = pgo.GetComponentInChildren<BatteryVisualLogic>(true);
        if (bvl != null && bvl.gameObject.activeSelf != visible)
            bvl.gameObject.SetActive(visible);
    }

    private static Quaternion GetItemWorldRot(RackSlot slot, PhysGrabObject pgo)
    {
        var attrs = pgo.GetComponent<ItemAttributes>();
        if (attrs != null && attrs.item != null && attrs.item.itemType == SemiFunc.itemType.melee)
            return slot.BayTransform.rotation * Quaternion.Euler(0f, 0f, 90f);
        return slot.GetSlotWorldRot();
    }

    private void RackItemIntoSlot(PhysGrabObject pgo, string key, RackSlot slot, bool playSound)
    {
        if (slot.IsEmpty) slot.ItemKey = key;
        int idx = slot.Stack.Count;
        slot.Stack.Add(pgo);

        Vector3 wp = slot.GetSlotWorldPos(idx);
        pgo.Teleport(wp, GetItemWorldRot(slot, pgo));
        pgo.OverrideKinematic(0.25f);
        SetBatteryVisualVisible(pgo, !Plugin.HideBatteryWhileRacked.Value);
        if (playSound)
            MenuManager.instance?.soundTick?.Play(wp, 1f, 1f, 1f, 1f);
    }

    private void Update()
    {
        if (_anchorTransform == null || !Plugin.EnableMod.Value) return;

        var mainCam = GameDirector.instance?.MainCamera ?? Camera.main;
        if (Plugin.EnableLayoutHotkeys.Value && mainCam != null)
        {
            if (Plugin.SpawnRackKey.Value != KeyCode.None && Input.GetKeyDown(Plugin.SpawnRackKey.Value))
                SpawnRackAtCrosshair(mainCam);
            else if (Plugin.MoveNearestKey.Value != KeyCode.None && Input.GetKeyDown(Plugin.MoveNearestKey.Value))
                MoveNearestRackToCrosshair(mainCam);
            else if (Plugin.RotateNearestKey.Value != KeyCode.None && Input.GetKeyDown(Plugin.RotateNearestKey.Value))
                RotateNearestRack(mainCam);
            else if (Plugin.RemoveNearestKey.Value != KeyCode.None && Input.GetKeyDown(Plugin.RemoveNearestKey.Value))
                RemoveNearestRack(mainCam);
            else if (Plugin.ReorganizeNowKey.Value != KeyCode.None && Input.GetKeyDown(Plugin.ReorganizeNowKey.Value))
                OrganizeTruckItems();
            else if (Input.GetKeyDown(KeyCode.F11))
                SpawnTestArsenal();
        }

        if (!SemiFunc.IsMasterClientOrSingleplayer())
        {
            // Non-host client: hide/restore battery bars near rack slots
            _clientBatteryTimer += Time.deltaTime;
            if (_clientBatteryTimer >= 0.25f)
            {
                _clientBatteryTimer = 0f;
                SyncClientBatteryVisuals(mainCam);
            }
            return;
        }

        if (_recentlyReleased.Count > 0)
        {
            var keys = new List<PhysGrabObject>(_recentlyReleased.Keys);
            foreach (var k in keys)
            {
                if (k == null) { _recentlyReleased.Remove(k!); continue; }
                _recentlyReleased[k] -= Time.deltaTime;
                if (_recentlyReleased[k] <= 0f) _recentlyReleased.Remove(k);
            }
        }

        foreach (var slot in AllSlots())
        {
            for (int i = slot.Stack.Count - 1; i >= 0; i--)
            {
                var pgo = slot.Stack[i];
                if (pgo == null || !pgo.gameObject.activeInHierarchy)
                {
                    slot.Stack.RemoveAt(i);
                    continue;
                }
                if (pgo.grabbed)
                {
                    slot.Stack.RemoveAt(i);
                    pgo.OverrideKinematic(0f);
                    SetBatteryVisualVisible(pgo, true);
                    _recentlyReleased[pgo] = 1.5f;
                }
                else
                {
                    pgo.OverrideKinematic(0.25f);
                    SetBatteryVisualVisible(pgo, !Plugin.HideBatteryWhileRacked.Value);
                }
            }
            if (slot.IsEmpty) slot.ItemKey = null;
        }

        if (Plugin.EnableReturnToRack.Value && !SemiFunc.RunIsShop() && IsAnyPlayerNearTruck())
        {
            _snapScanTimer += Time.deltaTime;
            if (_snapScanTimer >= 0.25f)
            {
                _snapScanTimer = 0f;
                TrySnapNearbyItems();
            }
        }
    }

    private bool IsAnyPlayerNearTruck()
    {
        if (_anchorTransform == null) return false;
        var players = GameDirector.instance?.PlayerList;
        if (players == null || players.Count == 0) return true;
        foreach (var p in players)
            if (p != null && Vector3.Distance(p.transform.position, _anchorTransform.position) <= 12f)
                return true;
        return false;
    }

    private void SyncClientBatteryVisuals(Camera? mainCam)
    {
        if (_anchorTransform == null || !Plugin.HideBatteryWhileRacked.Value)
        {
            foreach (var pgo in _clientHiddenBatteries)
                if (pgo != null) SetBatteryVisualVisible(pgo, true);
            _clientHiddenBatteries.Clear();
            return;
        }
        if (mainCam != null && Vector3.Distance(mainCam.transform.position, _anchorTransform.position) > 12f)
            return;

        var stillNear = new HashSet<PhysGrabObject>();
        foreach (var attrs in FindObjectsOfType<ItemAttributes>())
        {
            if (attrs == null || ClassifyItem(attrs) == RackCategory.None) continue;
            var pgo = attrs.GetComponent<PhysGrabObject>();
            if (pgo == null || pgo.grabbed || !pgo.gameObject.activeInHierarchy) continue;

            foreach (var slot in AllSlots())
            {
                if (Vector3.Distance(pgo.transform.position, slot.GetSlotWorldPos(0)) <= 0.38f)
                {
                    SetBatteryVisualVisible(pgo, false);
                    stillNear.Add(pgo);
                    _clientHiddenBatteries.Add(pgo);
                    break;
                }
            }
        }

        var toRestore = new List<PhysGrabObject>();
        foreach (var pgo in _clientHiddenBatteries)
            if (pgo == null || !stillNear.Contains(pgo)) toRestore.Add(pgo!);
        foreach (var pgo in toRestore)
        {
            if (pgo != null) SetBatteryVisualVisible(pgo, true);
            _clientHiddenBatteries.Remove(pgo!);
        }
    }

    private void TrySnapNearbyItems()
    {
        float snapDist = Plugin.ReturnSnapDistance.Value;
        foreach (var attrs in FindObjectsOfType<ItemAttributes>())
        {
            if (attrs == null || ClassifyItem(attrs) == RackCategory.None) continue;
            var pgo = attrs.GetComponent<PhysGrabObject>();
            if (pgo == null || pgo.grabbed || IsAlreadyRacked(pgo) || _recentlyReleased.ContainsKey(pgo)) continue;

            string key = GetItemKey(attrs);
            RackSlot? best = null;
            float bestDist = snapDist;

            foreach (var slot in AllSlots())
            {
                if (!slot.CanAccept(key)) continue;
                float d = Vector3.Distance(pgo.transform.position, slot.GetSlotWorldPos(slot.Stack.Count));
                if (d < bestDist) { bestDist = d; best = slot; }
            }

            if (best != null)
                RackItemIntoSlot(pgo, key, best, playSound: true);
        }
    }

    private bool RaycastTruckSurface(Camera mainCam, out Vector3 localPos, out float localYaw)
    {
        localPos = Vector3.zero;
        localYaw = 0f;
        if (_anchorTransform == null) return false;

        var hits = Physics.RaycastAll(mainCam.transform.position, mainCam.transform.forward, 8f, ~0, QueryTriggerInteraction.Ignore);
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (var h in hits)
        {
            if (h.collider == null) continue;
            if (PlayerAvatar.instance != null && h.collider.transform.IsChildOf(PlayerAvatar.instance.transform)) continue;

            bool hitOwnRack = false;
            foreach (var b in _bays)
                if (b.Go != null && h.collider.transform.IsChildOf(b.Go.transform)) { hitOwnRack = true; break; }
            if (hitOwnRack) continue;

            localPos = _anchorTransform.InverseTransformPoint(h.point);
            Vector3 toPlayer = mainCam.transform.position - h.point;
            toPlayer.y = 0f;
            float worldYaw = toPlayer.sqrMagnitude > 0.001f
                ? Quaternion.LookRotation(toPlayer.normalized, Vector3.up).eulerAngles.y
                : 0f;
            localYaw = Mathf.DeltaAngle(_anchorTransform.eulerAngles.y, worldYaw);
            return true;
        }
        return false;
    }

    private RackBay? FindNearestBay(Vector3 worldPos, float maxDist = 4.5f)
    {
        RackBay? best = null;
        float bestD = maxDist;
        foreach (var b in _bays)
        {
            if (b.Go == null) continue;
            float d = Vector3.Distance(worldPos, b.Go.transform.position);
            if (d < bestD) { bestD = d; best = b; }
        }
        return best;
    }

    private void SyncBayItems(RackBay bay)
    {
        if (!SemiFunc.IsMasterClientOrSingleplayer()) return;
        foreach (var slot in bay.Slots)
        {
            for (int i = 0; i < slot.Stack.Count; i++)
                if (slot.Stack[i] != null && !slot.Stack[i].grabbed)
                    slot.Stack[i].Teleport(slot.GetSlotWorldPos(i), GetItemWorldRot(slot, slot.Stack[i]));
        }
    }

    private void SpawnRackAtCrosshair(Camera mainCam)
    {
        if (!RaycastTruckSurface(mainCam, out Vector3 lp, out float yaw)) return;
        var data = new RackPlacementData
        {
            x = (float)Math.Round(lp.x, 4),
            y = (float)Math.Round(lp.y, 4),
            z = (float)Math.Round(lp.z, 4),
            rotY = (float)Math.Round(yaw, 1),
            scale = Plugin.DefaultRackScale.Value
        };
        var bay = SpawnBay(data);
        SaveLayout();
        MenuManager.instance?.soundConfirm?.Play(bay.Go.transform.position, 1f, 1f, 1f, 1f);
        Plugin.Log.LogInfo($"[F8 SPAWN] Rack #{_bays.Count} at ({data.x}, {data.y}, {data.z}) rotY={data.rotY}");
    }

    private void MoveNearestRackToCrosshair(Camera mainCam)
    {
        var bay = FindNearestBay(mainCam.transform.position, 6f);
        if (bay == null || !RaycastTruckSurface(mainCam, out Vector3 lp, out float yaw)) return;

        bay.Data.x = (float)Math.Round(lp.x, 4);
        bay.Data.y = (float)Math.Round(lp.y, 4);
        bay.Data.z = (float)Math.Round(lp.z, 4);
        bay.Data.rotY = (float)Math.Round(yaw, 1);
        ApplyBayTransform(bay.Go.transform, bay.Data);
        SyncBayItems(bay);
        SaveLayout();
        MenuManager.instance?.soundTick?.Play(bay.Go.transform.position, 1f, 1f, 1f, 1f);
        Plugin.Log.LogInfo($"[F7 MOVE] Moved rack to ({bay.Data.x}, {bay.Data.y}, {bay.Data.z}) rotY={bay.Data.rotY}");
    }

    private void RotateNearestRack(Camera mainCam)
    {
        var bay = FindNearestBay(mainCam.transform.position, 6f);
        if (bay == null) return;

        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
            bay.Data.rotY = Mathf.Round(bay.Data.rotY / 90f) * 90f;
        else if (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
            bay.Data.rotY = (float)Math.Round(bay.Data.rotY - 15f, 1);
        else
            bay.Data.rotY = (float)Math.Round(bay.Data.rotY + 15f, 1);

        ApplyBayTransform(bay.Go.transform, bay.Data);
        SyncBayItems(bay);
        SaveLayout();
        MenuManager.instance?.soundTick?.Play(bay.Go.transform.position, 1f, 1f, 1f, 1f);
        Plugin.Log.LogInfo($"[F9 ROTATE] rotY={bay.Data.rotY}");
    }

    private void SpawnTestArsenal()
    {
        if (_anchorTransform == null || !SemiFunc.IsMasterClientOrSingleplayer()) return;

        // Toggle: if test items are already spawned, remove them all
        _devSpawnedItems.RemoveAll(g => g == null);
        if (_devSpawnedItems.Count > 0)
        {
            foreach (var go in _devSpawnedItems)
                Destroy(go);
            _devSpawnedItems.Clear();
            Plugin.Log.LogInfo("[DEV F11] Cleared all test arsenal items.");
            return;
        }

        if (StatsManager.instance?.itemDictionary == null) return;

        int spawned = 0;
        foreach (var item in StatsManager.instance.itemDictionary.Values)
        {
            if (item == null || item.prefab == null) continue;
            RackCategory cat = ClassifyItemDef(item);
            if (cat == RackCategory.None) continue;

            string key = !string.IsNullOrEmpty(item.itemName) ? item.itemName : item.name;
            var slot = FindSlotForItem(cat, key);
            if (slot == null) continue;

            Vector3 wp = slot.GetSlotWorldPos(slot.Stack.Count);
            Quaternion wr = slot.GetSlotWorldRot();
            var prefabObj = Resources.Load<GameObject>($"Items/{item.name}");
            if (prefabObj == null) continue;

            var go = Instantiate(prefabObj, wp, wr);
            _devSpawnedItems.Add(go);
            var pgo = go.GetComponent<PhysGrabObject>();
            if (pgo != null)
            {
                RackItemIntoSlot(pgo, key, slot, playSound: false);
                spawned++;
            }
        }
        Plugin.Log.LogInfo($"[DEV F11] Spawned {spawned} small/medium test arsenal items onto the racks!");
    }

    private void RemoveNearestRack(Camera mainCam)
    {
        var bay = FindNearestBay(mainCam.transform.position, 4.5f);
        if (bay == null) return;

        // Release any items pinned to this rack
        if (SemiFunc.IsMasterClientOrSingleplayer())
        {
            foreach (var slot in bay.Slots)
                foreach (var pgo in slot.Stack)
                    if (pgo != null)
                    {
                        pgo.OverrideKinematic(0f);
                        SetBatteryVisualVisible(pgo, true);
                    }
        }

        Vector3 pos = bay.Go.transform.position;
        Destroy(bay.Go);
        _bays.Remove(bay);
        SaveLayout();
        MenuManager.instance?.soundDeny?.Play(pos, 1f, 1f, 1f, 1f);
        Plugin.Log.LogInfo($"[F10 REMOVE] Removed rack (remaining: {_bays.Count}).");
    }
}
