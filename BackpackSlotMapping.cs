using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.Common;

namespace BackpackRaceFix;

// The appended slots are aliases of the canonical XSkills inventory. Never
// allocate substitute slots or move item stacks to repair a failed alias.
internal static class BackpackSlotMapping
{
    private const string XSkillsOwner = "XSkillsPatch";
    private sealed class LinkedProperty(Type type)
    {
        public readonly PropertyInfo? Property = AccessTools.Property(type, "Linked");
    }
    private static readonly ConditionalWeakTable<Type, LinkedProperty> LinkedProperties = new();

    public static void Install(Harmony harmony)
    {
        // Install before any GUI is compiled, including our own GUI guards.
        harmony.Patch(AccessTools.DeclaredPropertyGetter(typeof(InventoryPlayerBackpacks), "Count"),
            postfix: new HarmonyMethod(typeof(BackpackSlotMapping), nameof(CountPostfix))
            { priority = Priority.Last, after = [XSkillsOwner] });
        harmony.Patch(AccessTools.DeclaredPropertyGetter(typeof(InventoryPlayerBackpacks), "Item"),
            prefix: new HarmonyMethod(typeof(BackpackSlotMapping), nameof(GetPrefix))
            { priority = Priority.First, before = [XSkillsOwner] });
        harmony.Patch(AccessTools.DeclaredPropertySetter(typeof(InventoryPlayerBackpacks), "Item"),
            prefix: new HarmonyMethod(typeof(BackpackSlotMapping), nameof(SetPrefix))
            { priority = Priority.First, before = [XSkillsOwner] });
    }

    private static bool TryLayout(InventoryPlayerBackpacks inventory, out int physicalCount, out InventoryBase? extra)
    {
        physicalCount = 0;
        extra = null;
        // Do not replace the contracts of backpack subclasses or other slot mods.
        if (inventory.GetType() != typeof(InventoryPlayerBackpacks) || inventory.Api?.Side != EnumAppSide.Client
            || inventory.bagSlots == null || inventory.bagInv == null) return false;
        var candidate = inventory.Player?.InventoryManager?.GetOwnInventory("xskillshotbar") as InventoryBase;
        if (candidate?.GetType().FullName != "XSkills.XSkillsPlayerInventory") return false;
        var linked = LinkedProperties.GetValue(candidate.GetType(), type => new LinkedProperty(type)).Property;
        if (linked?.PropertyType != typeof(bool)) return false;
        // An unlinked inventory still establishes a known layout, with no aliases.
        if ((bool)linked.GetValue(candidate)!) extra = candidate;
        physicalCount = inventory.bagSlots.Length + inventory.bagInv.Count;
        return true;
    }

    public static void CountPostfix(InventoryPlayerBackpacks __instance, ref int __result)
    {
        if (!TryLayout(__instance, out int physical, out var extra)) return;
        int was = __result, extraCount = extra?.Count ?? 0, expected = physical + extraCount;
        if (__result != expected)
            HotfixDiagnostics.Report("backpack-count-repair", () => $"Corrected backpack count {was} -> {expected}; physical={physical}; canonicalExtra={extraCount}. " + DescribePatches());
        __result = expected;
    }

    public static bool GetPrefix(InventoryPlayerBackpacks __instance, int slotId, ref ItemSlot? __result)
    {
        if (!TryLayout(__instance, out int physical, out var extra))
        {
            if(__instance.Api?.Side == EnumAppSide.Client && __instance.bagSlots != null && __instance.bagInv != null &&
                slotId >= __instance.bagSlots.Length + __instance.bagInv.Count)
                HotfixDiagnostics.Report("backpack-alias-fallback", () => $"Extra-slot lookup {slotId} fell back to original mapping. " + RuntimeLayout(__instance));
            return true;
        }
        int equipment = __instance.bagSlots.Length;
        if (slotId < 0) __result = null;
        else if (slotId < equipment) __result = __instance.bagSlots[slotId];
        else if (slotId < physical) __result = __instance.bagInv[slotId - equipment];
        else if (extra != null && slotId - physical < extra.Count) __result = extra[slotId - physical];
        else __result = null;
        return false;
    }

    public static bool SetPrefix(InventoryPlayerBackpacks __instance, int slotId, ItemSlot value)
    {
        if (!TryLayout(__instance, out int physical, out var extra)) return true;
        if (slotId < 0 || slotId >= physical + (extra?.Count ?? 0)) throw new ArgumentOutOfRangeException(nameof(slotId));
        if (value == null) throw new ArgumentNullException(nameof(value));
        int equipment = __instance.bagSlots.Length;
        if (slotId < equipment) __instance.bagSlots[slotId] = value;
        else if (slotId < physical) __instance.bagInv[slotId - equipment] = value;
        else extra![slotId - physical] = value;
        return false;
    }

    public static string Inspect(InventoryPlayerBackpacks inventory)
        => TryLayout(inventory, out _, out _) ? Layout(inventory) + " " + DescribePatches() : Layout(inventory) + " " + RuntimeLayout(inventory);

    // Cheap enough to compare once per second; reading the patch list is not.
    public static string Layout(InventoryPlayerBackpacks inventory)
    {
        if (!TryLayout(inventory, out int physical, out var extra)) return "Canonical XSkills mapping not applicable.";
        int count = inventory.Count;
        var missing = new List<int>();
        var wrongAliases = new List<int>();
        for (int i = 0; i < count; i++)
        {
            var slot = inventory[i];
            if (slot == null) missing.Add(i);
            if (i >= physical && (extra == null || i - physical >= extra.Count || !ReferenceEquals(slot, extra[i - physical]))) wrongAliases.Add(i);
        }
        return $"Backpack mapping: count={count}; physical={physical}; canonicalExtra={extra?.Count ?? 0}; missing=[{string.Join(",", missing)}]; wrongAliases=[{string.Join(",", wrongAliases)}].";
    }

    private static string RuntimeLayout(InventoryPlayerBackpacks inventory)
    {
        var player = inventory.Api?.World == null ? null : inventory.Player;
        var candidate = player?.InventoryManager?.GetOwnInventory("xskillshotbar");
        return $"backpackType={inventory.GetType().FullName}; side={inventory.Api?.Side}; playerPresent={player!=null}; extraType={candidate?.GetType().FullName ?? "absent"}; " + DescribePatches();
    }

    private static string DescribePatches()
    {
        string Describe(string property)
        {
            var info = Harmony.GetPatchInfo(AccessTools.DeclaredPropertyGetter(typeof(InventoryPlayerBackpacks), property));
            if (info == null) return "none";
            return string.Join(",", info.Prefixes.Concat(info.Postfixes).Select(p =>
                $"{p.owner}:{p.PatchMethod.DeclaringType?.FullName}.{p.PatchMethod.Name}@{p.PatchMethod.Module.ModuleVersionId}"));
        }
        return $"Count patches=[{Describe("Count")}]; Item patches=[{Describe("Item")}].";
    }
}
