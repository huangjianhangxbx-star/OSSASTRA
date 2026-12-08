using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Ossastra.CharacterCore;
using Ossastra.Characters;
using Ossastra.Commerce;
using Ossastra.Commerce.Persistence;
using Ossastra.Commerce.Runtime;
using Ossastra.Inventory;
using UnityEngine;
using CharacterRoot = Ossastra.Characters.CharacterRoot;

// 以独立进程运行 write 和 read，使用真实经济快照编码器、存储及库存恢复。角色和物理使用宿主夹具。
internal sealed class FixedPickupTests : IInventoryStartupAdapter, ICommerceAccessPolicy
{
    const string Map = "fixture-map", Profile = "interact01-fixed-pickup";
    readonly InventorySession session = new InventorySession();
    readonly ItemDefinitionSO reward = new ItemDefinitionSO { definitionId = "relic", displayName = "石像遗物", maxStack = 3 };
    readonly ItemDefinitionSO filler = new ItemDefinitionSO { definitionId = "trade-coin", displayName = "占位", maxStack = 1 };
    readonly CharacterControlCoordinator controls = new CharacterControlCoordinator();
    readonly CommerceFileSaveStore store;
    CommerceEconomy economy;
    CommerceSaveCoordinator writer;
    public CommerceAccess Check(string actorId, string merchantId, long generation) => null;

    FixedPickupTests(string directory)
    {
        store = new CommerceFileSaveStore(directory);
        foreach (var name in new[] { "hero", "partner" })
        {
            var member = new CharacterRoot { ActorId = name };
            member.components[typeof(CharacterEquipment)] = new CharacterEquipment { State = new EquipmentState(name, 100) };
            controls.Characters.Add(member);
        }
        controls.Current = controls.Characters[0];
        Set("coordinator", controls);
        Set("catalog", new[] { reward, filler });
        Set("chest", new Transform());
        session.ConfigureStartupAdapter(this);
    }
    void Set(string field, object value) => typeof(InventorySession).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(session, value);
    void Start() => typeof(InventorySession).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(session, null);
    public void OnInventoryReady(InventorySession s) { }
    public bool RestoreOrSeed(InventorySession s, out bool seed, out string error)
    {
        economy = new CommerceEconomy(s.Ledger, this);
        var loaded = store.Load(Profile);
        seed = loaded.Status == CommerceSaveLoadStatus.Missing;
        error = loaded.Error;
        if (seed || loaded.Status == CommerceSaveLoadStatus.Invalid) return seed;
        var state = CommerceSnapshotCodec.Decode(loaded.Snapshot.Payload);
        var candidate = s.PrepareRuntimeState(state.inventoryRuntime, state.economy.inventory, out error);
        if (candidate == null) return false;
        var restored = economy.Restore(state.economy);
        if (!restored.Ok) { error = restored.Reason; return false; }
        s.PublishRuntimeState(candidate);
        return true;
    }
    void QueueSave(long revision)
    {
        var state = new CommerceRuntimeSnapshot { revision = revision, economy = economy.Capture(), inventoryRuntime = session.CaptureRuntimeState() };
        writer.MarkDirty(revision);
        writer.RequestSave(revision, CommerceSnapshotCodec.Encode(state), 2, state.economy.definitionFingerprint);
    }
    void Save(long revision)
    {
        QueueSave(revision);
        if (!writer.FlushAsync().GetAwaiter().GetResult()) throw new IOException(writer.Status.LastError);
    }
    InventoryResult Register(string id, int count = 2) => session.RegisterFixedPickup(Map, id, new Vector3(1, 0, 0), "石像", reward, count);
    InventoryResult Take(string id) => session.TakeFixedPickup(Map, id, controls.Current, controls.ControlRevision);
    static void Assert(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }
    void Write()
    {
        Assert(store.Load(Profile).Status == CommerceSaveLoadStatus.Missing, "isolated empty test slot");
        Start();
        writer = new CommerceSaveCoordinator(store, Profile, "writer");
        session.ConfigureEditGate(() => writer.Status.CanEdit);
        Save(1);
        var old = new FixedPickupTests(Path.GetDirectoryName(store.PathForProfile(Profile)));
        old.Start();
        Assert(old.session.Ready && old.Register("new-content").Ok, "an existing snapshot accepts a new authored source");
        Assert(!Register("bad:identity").Ok && !Register("overstack", 4).Ok, "reject ambiguous identities and multiple stacks");
        var a = Register("statue-a");
        var b = Register("statue-b");
        Assert(a.Ok && b.Ok && a.ItemId != b.ItemId, "same definition in two independent sources");
        Assert(Register("statue-a").Ok && !Register("statue-a", 1).Ok, "idempotent registration, conflicting reward rejected");
        Assert(!session.AccessibleExternal.Contains(a.ItemId) && !session.WorldContainerIds.Contains(a.ItemId) &&
            !session.SetActiveExternal(a.ItemId), "fixed sources have no container UI, marker or bulk transfer context");
        var initial = session.Ledger.Items.Single(i => i.Location.ContainerId == a.ItemId);
        Assert(!session.Move(session.Ledger.Plan(initial.Id, "safe")).Ok && !session.QuickTransfer(initial.Id).Ok, "generic move and quick transfer cannot bypass pickup");
        Assert(session.Ledger.Grant("team", filler.definitionId, 10).Ok, "fill all ten team cells");
        var firstSlot = session.Ledger.Items.First(i => i.Location.ContainerId == "team");
        Assert(!session.Move(session.Ledger.Plan(firstSlot.Id, a.ItemId, 1, 0, 0)).Ok, "drag/swap into a fixed source is rejected");
        Assert(!Take("statue-a").Ok && session.HasFixedPickup(Map, "statue-a"), "full pack retains the complete source");
        Assert(session.Move(session.Ledger.Plan(firstSlot.Id, "safe")).Ok, "free a cell");
        session.ConfigureEditGate(() => false);
        Assert(!Take("statue-a").Ok && !Register("during-fault").Ok, "save failure freezes pickup and first grant");
        session.ConfigureEditGate(() => writer.Status.CanEdit);
        int oldRevision = controls.ControlRevision++;
        Assert(!session.TakeFixedPickup(Map, "statue-a", controls.Current, oldRevision).Ok, "obsolete control revision is rejected");
        controls.Current.transform.position = new Vector3(20, 0, 0);
        Assert(!Take("statue-a").Ok, "out-of-range pickup is rejected");
        controls.Current.transform.position = new Vector3();
        Save(2);
        Assert(Take("statue-a").Ok && !Take("statue-a").Ok, "one complete transfer, duplicate press rejected");
        Assert(session.Ledger.Find(initial.Id)?.Location.ContainerId == "team" &&
            session.Ledger.Find(initial.Id).Quantity == 2, "existing item identity and quantity moved to team");
        session.ReclaimEmptyGround();
        Assert(session.Ledger.Container(a.ItemId) != null && session.HasFixedPickup(Map, "statue-b"), "empty source survives reclaim and sibling remains available");
        session.SetActiveMap("other");
        Assert(!session.HasFixedPickup(Map, "statue-b") && !Take("statue-b").Ok, "cross-map request is rejected");
        session.SetActiveMap(Map);
        Assert(Register("statue-a").Ok && !session.HasFixedPickup(Map, "statue-a"), "returning to the map does not reseed");
        var invalid = session.CaptureRuntimeState();
        invalid.activeExternalId = b.ItemId;
        Assert(session.ValidateRuntimeState(invalid, session.Ledger.Capture()) != null, "restore rejects fixed source as an active chest");
        invalid.activeExternalId = null;
        var inventory = session.Ledger.Capture();
        inventory.items.Single(i => i.containerId == b.ItemId).quantity = 1;
        Assert(session.ValidateRuntimeState(invalid, inventory) != null, "snapshot refuses a partially taken source");
        using (File.Open(store.PathForProfile(Profile) + ".write.lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            QueueSave(3);
            Assert(!writer.FlushAsync().GetAwaiter().GetResult() && writer.Status.HasFailure && !writer.Status.IsSaved,
                "actual file lock prevents write and save coordinator reports the failure");
            Assert(!Take("statue-b").Ok && session.HasFixedPickup(Map, "statue-b"), "real failed-write gate preserves sibling source");
            var previous = new FixedPickupTests(Path.GetDirectoryName(store.PathForProfile(Profile)));
            previous.Start();
            Assert(previous.session.Ready && previous.session.HasFixedPickup(Map, "statue-a") &&
                !previous.session.Ledger.Items.Any(i => i.DefinitionId == reward.definitionId && i.Location.ContainerId == "team"),
                "last persisted snapshot retains both the unclaimed source and the pre-pickup team");
        }
        Assert(writer.RetryAsync().GetAwaiter().GetResult() && writer.Status.IsSaved, "save retry persists latest state without replay");
        Save(4);
    }
    void Read()
    {
        Assert(store.Load(Profile).Status == CommerceSaveLoadStatus.Loaded, "cold process opened on-disk snapshot");
        Start();
        Assert(session.Ready && Register("statue-a").Ok && Register("statue-b").Ok, "restore and reconnect both authored sources");
        Assert(!Take("statue-a").Ok && !session.HasFixedPickup(Map, "statue-a") && session.HasFixedPickup(Map, "statue-b") &&
            session.Ledger.Items.Where(i => i.Location.ContainerId == "team" && i.DefinitionId == reward.definitionId).Sum(i => i.Quantity) == 2,
            "restored team and both source states agree after repeated saves");
        string isolated = Path.Combine(Path.GetDirectoryName(store.PathForProfile(Profile)), "corrupt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(isolated);
        var corrupt = new FixedPickupTests(isolated);
        File.WriteAllBytes(corrupt.store.PathForProfile(Profile), new byte[] { 1, 2, 3 });
        corrupt.Start();
        Assert(!corrupt.session.Ready && !corrupt.Register("statue-a").Ok, "corrupt envelope cannot fall back to a new reward");
    }
    public static void Main(string[] args)
    {
        if (args.Length != 2 || args[0] != "write" && args[0] != "read") throw new ArgumentException("write|read <isolated test directory>");
        var fixture = new FixedPickupTests(args[1]);
        if (args[0] == "write") fixture.Write();
        else fixture.Read();
    }
}
