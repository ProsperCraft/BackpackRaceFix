using HarmonyLib;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.Common;

namespace BackpackRaceFix;

public sealed class BackpackRaceFixModSystem : ModSystem
{
    private const string HarmonyId = "com.prospercraft.backpackracefix";
    private Harmony? harmony;
    private Vintagestory.API.Client.ICoreClientAPI? clientApi;
    private long mappingTick;
    private Action? inspector;

    // Universal only so that servers can require it: everything it fixes happens on the client.
    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Client;

    // Another mod or a game update can break one guard. The others must still be installed.
    private static void Try(ICoreAPI api, string part, Action install)
    {
        try { install(); }
        catch (Exception e) { api.Logger.Error("[Backpack Race Fix] {0} is not active: {1}", part, e); }
    }

    public override void StartPre(ICoreAPI api)
    {
        if (api.Side != EnumAppSide.Client || Harmony.HasAnyPatches(HarmonyId)) return;

        harmony = new Harmony(HarmonyId);
        HotfixDiagnostics.Start(api.Logger, Mod?.Info?.Version ?? "?");
        Try(api, "slot mapping", () => BackpackSlotMapping.Install(harmony));
        Try(api, "inventory walk guard", () => InventoryWalkGuard.Install(harmony));
        Try(api, "slot grid guard", () => BackpackGridGuard.Install(harmony));
        Try(api, "item placement guard", () => BackpackPlacementGuard.Install(harmony));
        Try(api, "bag guard", () => InstallBagGuard(harmony));
        Try(api, "Hydrate or Diedrate guard", () => InstallThirstGuard(harmony));
        Try(api, "GUI teardown guard", () => InstallGuiGuard(harmony));
        Try(api, "Vintage Rift guard", () => InstallRiftGuard(harmony));
    }

    private static void InstallBagGuard(Harmony harmony)
    {
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(BagInventory), nameof(BagInventory.ReloadBagInventory)),
            prefix: new HarmonyMethod(typeof(HotfixDiagnostics), nameof(HotfixDiagnostics.ReloadPrefix)),
            finalizer: new HarmonyMethod(typeof(HotfixDiagnostics), nameof(HotfixDiagnostics.ReloadFinalizer))
        );
        var bagGetterFinalizer = new HarmonyMethod(
            typeof(BackpackRaceFixModSystem),
            nameof(BagGetterFinalizer)
        )
        {
            priority = Priority.Last
        };
        harmony.Patch(
            AccessTools.DeclaredPropertyGetter(typeof(BagInventory), "Item"),
            finalizer: bagGetterFinalizer
        );
    }

    private static void InstallThirstGuard(Harmony harmony)
    {
        var liquidEncumbranceType = AccessTools.TypeByName(
            "HydrateOrDiedrate.encumbrance.EntityBehaviorLiquidEncumbrance"
        );
        if (liquidEncumbranceType == null) return;
        var checkInventoryForEncumbrance = AccessTools.DeclaredMethod(
            liquidEncumbranceType,
            "CheckInventoryForEncumbrance"
        );
        if (checkInventoryForEncumbrance != null)
        {
            var thirstScanFinalizer = new HarmonyMethod(
                typeof(BackpackRaceFixModSystem),
                nameof(ThirstInventoryScanFinalizer)
            )
            {
                priority = Priority.Last
            };
            harmony.Patch(checkInventoryForEncumbrance, finalizer: thirstScanFinalizer);
        }
    }

    private static void InstallGuiGuard(Harmony harmony)
    {
        var guiPostRenderFinalizer = new HarmonyMethod(
            typeof(BackpackRaceFixModSystem),
            nameof(GuiComposerPostRenderFinalizer)
        )
        {
            priority = Priority.Last
        };
        harmony.Patch(
            AccessTools.DeclaredMethod(typeof(Vintagestory.API.Client.GuiComposer), "PostRender"),
            finalizer: guiPostRenderFinalizer
        );
    }

    private static void InstallRiftGuard(Harmony harmony)
    {
        var vintageRiftHarmonySystem = AccessTools.TypeByName("VintageRift.Modules.HarmonyModSystem");
        if (vintageRiftHarmonySystem == null) return;
        var vintageRiftStart = AccessTools.DeclaredMethod(vintageRiftHarmonySystem, "Start");
        if (vintageRiftStart != null)
        {
            harmony.Patch(
                vintageRiftStart,
                prefix: new HarmonyMethod(typeof(BackpackRaceFixModSystem), nameof(VintageRiftStartPrefix))
            );
        }
    }

    private static Exception? BagGetterFinalizer(BagInventory __instance, int slotId, Exception? __exception, ref ItemSlot? __result)
    {
        if (__exception is not ArgumentOutOfRangeException) return __exception;
        HotfixDiagnostics.BagFailure(__instance, slotId, __exception);

        // The outer backpack getter (including XSkills' extra-slot mapping) stays
        // intact. Only suppress a stale index into the live inner bag list.
        __result = null;
        return null;
    }

    private static Exception? ThirstInventoryScanFinalizer(Exception? __exception)
    {
        if (__exception is ArgumentOutOfRangeException)
            HotfixDiagnostics.Report("thirst-scan", "Suppressed encumbrance scan failure", __exception);
        // Hydrate-or-Diedrate scans the backpack periodically for liquid weight.
        // A synchronized bag resize can invalidate that scan; defer it one tick.
        return __exception is ArgumentOutOfRangeException ? null : __exception;
    }

    private static Exception? GuiComposerPostRenderFinalizer(Exception? __exception)
    {
        if (__exception is NullReferenceException)
            HotfixDiagnostics.Report("gui-postrender", "Suppressed GUI PostRender failure; cause unconfirmed", __exception);
        // A composer or one of its interactive elements can be torn down while
        // the login/reconnect frame is still finalizing. Dropping that one frame
        // is safer than terminating the client; unrelated exceptions still flow.
        return __exception is NullReferenceException ? null : __exception;
    }

    private static bool VintageRiftStartPrefix(object __instance)
    {
        var harmonyId = AccessTools.Property(__instance.GetType(), "HarmonyId")?.GetValue(__instance) as string;
        if (harmonyId != "vintagerift_miscpatches") return true;

        MethodBase? setToolMode = AccessTools.Method(
            "TabletopGames.CollectibleBehaviorChiseledPieceToolModes:SetToolMode"
        );

        bool runStart = setToolMode == null || Harmony.GetPatchInfo(setToolMode)?.Owners.Contains(harmonyId) != true;
        if (!runStart) HotfixDiagnostics.Report("rift-start", "Skipped duplicate Vintage Rift Start", null);
        return runStart;
    }

    public override void Dispose()
    {
        if(clientApi != null)
        {
            if(mappingTick != 0) clientApi.Event.UnregisterGameTickListener(mappingTick);
            if(inspector != null) clientApi.Event.LevelFinalize -= inspector;
        }
        harmony?.UnpatchAll(HarmonyId);
        harmony = null;
        HotfixDiagnostics.Stop();
        base.Dispose();
    }

    public override void StartClientSide(Vintagestory.API.Client.ICoreClientAPI api)
    {
        clientApi = api;
        string? previous = null;
        void Inspect()
        {
            var inventory = api.World?.Player?.InventoryManager?.GetOwnInventory("backpack") as InventoryPlayerBackpacks;
            string current = inventory == null ? "Backpack not yet available." : BackpackSlotMapping.Layout(inventory);
            if(current == previous) return;
            previous = current;
            api.Logger.Notification("[Backpack Race Fix] {0}", current);
        }
        inspector = Inspect;
        api.Event.LevelFinalize += Inspect;
        mappingTick = api.Event.RegisterGameTickListener(_ => Inspect(),1000);
        api.ChatCommands.Create("backpackfix").WithDescription("Check real backpack and XSkills slot mapping")
            .HandleWith(_ =>
            {
                var inventory = api.World.Player?.InventoryManager?.GetOwnInventory("backpack") as InventoryPlayerBackpacks;
                string current = inventory == null ? "Backpack not yet available." : BackpackSlotMapping.Inspect(inventory);
                api.Logger.Notification("[Backpack Race Fix] Manual inspection: {0}",current);
                return TextCommandResult.Success(current);
            });
    }
}
