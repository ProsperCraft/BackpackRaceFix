using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.Common;

namespace BackpackRaceFix;

internal static class InventoryWalkGuard
{
    public static void Install(Harmony harmony)
        => harmony.Patch(AccessTools.DeclaredMethod(typeof(EntityPlayer), nameof(EntityPlayer.WalkInventory)),
            transpiler: new HarmonyMethod(typeof(InventoryWalkGuard), nameof(Transpile)));

    public static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var invoke = AccessTools.Method(typeof(OnInventorySlot), "Invoke");
        var calls = code.Where(i => i.Calls(invoke)).ToArray();
        if (calls.Length != 1) throw new InvalidOperationException("Expected one WalkInventory slot callback.");
        calls[0].opcode = OpCodes.Call;
        calls[0].operand = AccessTools.Method(typeof(InventoryWalkGuard), nameof(InvokeAvailable));
        return code;
    }

    public static bool InvokeAvailable(OnInventorySlot handler, ItemSlot? slot)
    {
        if (slot != null) return handler(slot);
        HotfixDiagnostics.Report("inventory-walk-null", "Skipped unavailable slot in player inventory walk. Valid slots and callback stop behavior retained; no item changes.", null);
        return true;
    }
}
