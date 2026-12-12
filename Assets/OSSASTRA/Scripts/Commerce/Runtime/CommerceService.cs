/* 脚本：CommerceService
 * 功能：本地图唯一交易与共同保存组装根；接入账本、uGUI及显式领域值载荷，同修订串行保存。
 * 蓝花：按地图与实例身份保存，正式档按已落盘修订确认激活，编辑器直跑只保留本次试玩。
 * 时序：Awake注入库存启动适配器；按场景配置检查启动会话，随后先恢复，只有Missing才播种；Ready后才开放交互。
 * 退出：普通/退出保存统一记录已接受快照的修订与序号；依赖释放后只复用匹配的完整检查点，仍等待原writer排空。
 * 边界：不更新角色子模块、动画或音声，不暂停世界。后台只接收主线程冻结的字节。
 */
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using Ossastra.Inventory;
using Ossastra.UserInterface;
using Ossastra.Characters;
using Ossastra.Combat;
using Ossastra.Commerce.Persistence;
using Ossastra.Commerce.Presentation;
namespace Ossastra.Commerce.Runtime
{
    using CharacterRoot=Ossastra.Characters.CharacterRoot;
    public enum CommerceStartupIntent { Any, New, Continue }
    [DefaultExecutionOrder(-200)]
    [DisallowMultipleComponent]
    public sealed class CommerceService:MonoBehaviour,IInventoryStartupAdapter,ICommerceAccessPolicy,ICommercePresentationHost,ICommercePartnerPresentationHost
    {
        public InventorySession inventory;
        public InventoryView inventoryView;
        public CommerceUIRoot userInterface;
        public MerchantShop[] merchants=Array.Empty<MerchantShop>();
        public MerchantDefinitionSO[] merchantCatalog=Array.Empty<MerchantDefinitionSO>();
        public CommerceWorldContainer[] worldContainers=Array.Empty<CommerceWorldContainer>();
        public string mapId="commerce-map",profileId="commerce-main";
        [Tooltip("留空使用persistentDataPath/Commerce；验证档与正式档分别配置，不自动删除档案。")]
        public string saveDirectory;
        [Tooltip("由标题选档并传入会话后才允许访问存档。")]
        public bool requireExplicitStartup;
        [Min(.25f)] public float checkpointSeconds=3;
        public CommerceEconomy Economy {get;private set;}
        public CommerceSaveStatus SaveStatus=>saves?.Status;
        // 地图直跑只启用内存互动，换区与其他持久化参与者仍读取正式就绪状态。
        public bool Ready=>saves!=null&&InteractionReady;
        internal bool IsMapPreview => editorInventoryPreview;
        private bool InteractionReady=>isActiveAndEnabled&&initialized&&inventory!=null&&inventory.Ready;
        private bool CanEditCommerce=>editorInventoryPreview||saves?.Status.CanEdit==true;
        public string Diagnostic {get;private set;}="尚未初始化";
        public string SavePath=>store?.PathForProfile(profileId);
        public long Revision=>revision;
        private MerchantShop partnerMerchant;
        private CombatEngagementSession partnerEngagement;
        private string partnerProtagonistId, partnerActorId;
        private float partnerXRange, partnerYRange;
        private PartnerInteraction partnerInteraction;
        private string[] addedPartnerItemIds = Array.Empty<string>();
        private string AddedPartnerDefinition => partnerMerchant ? partnerMerchant.definition.definitionId : null;

        public CommerceStartupIntent StartupIntent {get;private set;}=CommerceStartupIntent.Any;
        public void ConfigureStartup(string selectedProfileId, string selectedSaveDirectory,
            CommerceStartupIntent intent)
        {
            if(initialized||restoring||saves!=null||editorInventoryPreview)throw new InvalidOperationException("档案会话已开始，不能换槽");
            if(string.IsNullOrWhiteSpace(selectedProfileId)||selectedProfileId.Length>256
                ||string.IsNullOrWhiteSpace(selectedSaveDirectory)||!Enum.IsDefined(typeof(CommerceStartupIntent),intent))
                throw new ArgumentException("档案 ID、目录或启动意图无效");
            profileId=selectedProfileId;
            saveDirectory=selectedSaveDirectory;
            StartupIntent=intent;
            startupConfigured=true;
        }
        /// <summary>正式横版组装在库存启动前指定固定叙事主角、实际伙伴商人及交战观察者。</summary>
        public void ConfigurePartnerInteraction(string protagonistId, string partnerId, MerchantShop shop,
            CombatEngagementSession engagement, float xRange = 2.4f, float yRange = .7f,
            IEnumerable<string> addedItemDefinitionIds = null)
        {
            if (initialized || restoring || Economy != null)
                throw new InvalidOperationException("伙伴互动必须在库存启动前装配。");
            if (string.IsNullOrWhiteSpace(protagonistId) || string.IsNullOrWhiteSpace(partnerId) ||
                protagonistId == partnerId || !shop || !shop.personalShop || !shop.definition ||
                !engagement || engagement.gameObject.scene != gameObject.scene || shop.gameObject.scene != gameObject.scene ||
                shop.GetComponent<CharacterRoot>()?.ActorId != partnerId ||
                !(xRange > 0 && xRange < float.PositiveInfinity && yRange > 0 && yRange < float.PositiveInfinity))
                throw new ArgumentException("伙伴互动需要两个稳定角色、实际个人店、同场交战观察者和有效距离。");

            var additions = (addedItemDefinitionIds ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray();
            var goodsIds = new HashSet<string>((shop.definition.goods ?? Array.Empty<MerchantGoodsConfig>())
                .Where(goods => goods?.item != null).Select(goods => goods.item.definitionId), StringComparer.Ordinal);
            if (additions.Any(id => string.IsNullOrWhiteSpace(id) || !goodsIds.Contains(id)))
                throw new ArgumentException("旧档兼容只允许明确新增的伙伴店商品。");

            addedPartnerItemIds = additions;
            partnerProtagonistId = protagonistId;
            partnerActorId = partnerId;
            partnerMerchant = shop;
            partnerEngagement = engagement;
            partnerXRange = xRange;
            partnerYRange = yRange;
            merchants ??= Array.Empty<MerchantShop>();
            if (!merchants.Contains(shop)) merchants = merchants.Append(shop).ToArray();
        }

        public bool CanOpenPartnerRole => TryGetPartnerInteraction(out _);

        public bool TryGetPartnerInteraction(out CharacterRoot other)
        {
            other = null;
            if (!TryResolvePartner(out var protagonist, out var partner, out var actor)) return false;
            other = actor == protagonist ? partner : protagonist;
            return true;
        }

        private bool TryResolvePartner(out CharacterRoot protagonist, out CharacterRoot partner, out CharacterRoot actor)
        {
            protagonist = null;
            partner = null;
            actor = null;
            if (!InteractionReady || !uiReady || closing || flushInProgress || !CanEditCommerce ||
                !partnerMerchant || userInterface.IsOpen || !inventoryView.IsPresentationReady ||
                inventoryView.IsOpen || inventoryView.HasCommerceCapture || inventoryView.BlocksInventoryShortcuts)
                return false;
            if (!targets.TryGetValue(partnerMerchant.Id ?? "", out var registered) || registered != partnerMerchant)
                return false;

            var control = inventory.Coordinator;
            if (!control || control.IsWorldInputCaptured || !control.IsIntentSamplingAllowed) return false;
            protagonist = control.Characters.FirstOrDefault(c => c && c.ActorId == partnerProtagonistId);
            partner = control.Characters.FirstOrDefault(c => c && c.ActorId == partnerActorId);
            actor = control.Current;
            return (actor == protagonist || actor == partner) && PartnerAvailable(protagonist, partner) &&
                !protagonist.ActionActive && !partner.ActionActive && protagonist.CanSimulateIntent && partner.CanSimulateIntent &&
                protagonist.GetComponent<CharacterAbilities>()?.IsBusy != true &&
                partner.GetComponent<CharacterAbilities>()?.IsBusy != true;
        }

        public bool TryOpenPartnerRole()
        {
            if (!TryResolvePartner(out var protagonist, out var partner, out var actor)) return false;
            var session = new PartnerInteraction(protagonist, partner, actor, inventory.Coordinator.ControlSelectionRevision);
            partnerInteraction = session;
            currentActor = actor.ActorId;
            currentTarget = partnerMerchant.Id;
            sessionGeneration++;
            try
            {
                if (!userInterface.OpenRoleMenu(currentTarget, partnerMerchant.displayName,
                    TargetScreenPosition(currentTarget), partnerMerchant.dialogue != null))
                {
                    CloseSession();
                    return false;
                }

                session.SetMovementHold(this, true);
                return true;
            }
            catch
            {
                userInterface.Close();
                if (partnerInteraction != null) CloseSession();
                throw;
            }
        }

        private bool PartnerAvailable(CharacterRoot protagonist, CharacterRoot partner)
        {
            if (!protagonist || !partner || protagonist == partner || !partnerMerchant ||
                !partnerMerchant.isActiveAndEnabled || partnerMerchant.gameObject != partner.gameObject ||
                !partnerEngagement || !partnerEngagement.IsAvailable || partnerEngagement.Engaged ||
                partnerEngagement.Coordinator != inventory.Coordinator) return false;
            var scene = gameObject.scene;
            if (!scene.isLoaded || protagonist.gameObject.scene != scene || partner.gameObject.scene != scene ||
                !protagonist.isActiveAndEnabled || !partner.isActiveAndEnabled || !protagonist.IsAlive || !partner.IsAlive ||
                protagonist.IsSimulationSuspended || partner.IsSimulationSuspended ||
                protagonist.StateMovement?.IsSideView != true || partner.StateMovement?.IsSideView != true ||
                protagonist.Vitals.IsHitReacting || partner.Vitals.IsHitReacting) return false;

            var delta = partner.transform.position - protagonist.transform.position;
            return Mathf.Abs(delta.x) <= partnerXRange && Mathf.Abs(delta.y) <= partnerYRange &&
                MerchantLineClear(protagonist, partnerMerchant);
        }

        private bool IsPartnerSessionValid()
        {
            var session = partnerInteraction;
            var control = inventory.Coordinator;
            // 商店会嵌套背包捕获，同一实控身份可继续。其他高优先级模态则终止本会话。
            return session != null && !closing && !flushInProgress && control &&
                !control.IsWorldInputCaptured && control.Current == session.Actor &&
                control.ControlSelectionRevision == session.SelectionRevision &&
                PartnerAvailable(session.Protagonist, session.Partner) && session.HasSameLiveBodies();
        }

        public bool IsPartnerRole(string targetId) =>
            partnerInteraction != null && partnerMerchant && targetId == partnerMerchant.Id && currentTarget == targetId;

        public void ReturnToPartnerMenu()
        {
            if (partnerInteraction == null) return;
            dialogue?.Cancel();
            dialogue = null;
            quotes.Clear();
            sessionGeneration++;
        }

        private sealed class PartnerInteraction
        {
            public readonly CharacterRoot Protagonist, Partner, Actor;
            private readonly int protagonistLife, partnerLife;
            private readonly string protagonistHit, partnerHit;
            public readonly int SelectionRevision;

            public PartnerInteraction(CharacterRoot protagonist, CharacterRoot partner, CharacterRoot actor, int selectionRevision)
            {
                Protagonist = protagonist;
                Partner = partner;
                Actor = actor;
                SelectionRevision = selectionRevision;
                protagonistLife = protagonist.Vitals.LifeRevision;
                partnerLife = partner.Vitals.LifeRevision;
                protagonistHit = protagonist.Vitals.LastResult;
                partnerHit = partner.Vitals.LastResult;
            }

            public bool HasSameLiveBodies() =>
                Protagonist.Vitals.LifeRevision == protagonistLife && Partner.Vitals.LifeRevision == partnerLife &&
                Protagonist.Vitals.LastResult == protagonistHit && Partner.Vitals.LastResult == partnerHit;

            public void SetMovementHold(object owner, bool held)
            {
                if (Protagonist) Protagonist.SetCompanionMovementHold(owner, held);
                if (Partner) Partner.SetCompanionMovementHold(owner, held);
            }
        }

        private readonly CommerceSnapshotParticipants snapshotParticipants=new CommerceSnapshotParticipants();
        private CommerceFileSaveStore store;
        private CommerceSaveCoordinator saves;
        private readonly Dictionary<string,MerchantShop> targets=new Dictionary<string,MerchantShop>(StringComparer.Ordinal);
        private readonly Dictionary<string,TradeQuote> quotes=new Dictionary<string,TradeQuote>(StringComparer.Ordinal);
        private readonly HashSet<string> dialogueFlags=new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, long> flowerRevisions = new Dictionary<string, long>(StringComparer.Ordinal);
        private CommerceDialogue dialogue;
        private string currentTarget,currentActor;
        private long revision,sessionGeneration,loadedSequence;
        private double lastSavedSimulation;
        private float nextCheckpoint;
        private bool initialized,uiReady,restoring,closing,flushInProgress,startupConfigured,editorInventoryPreview;
        private string sessionId;
        private bool finalizingPersistence;
        private byte[] lifecyclePayload;
        private long lifecycleRevision=-1,lifecycleSaveSequence=-1;
        private string lifecycleFailure;
        /// <summary>Awake组装期登记；库存开始恢复后封口，不能绕过已验证的共同快照边界。</summary>
        public void RegisterSnapshotParticipant(ICommerceSnapshotParticipant participant)
        {
            if(initialized||restoring||closing)throw new InvalidOperationException("领域必须在库存恢复前登记");
            snapshotParticipants.Register(participant);
        }
        private void Awake()
        {
            if(inventory==null){Diagnostic="CommerceService缺少InventorySession";enabled=false;return;}
            inventory.ConfigureStartupAdapter(this);
            // 禁用交易只撤下交易入口；普通背包继续可用。保存故障仍须守住同一编辑门。
            inventory.ConfigureEditGate(()=>CanEditCommerce);
        }
        /// <summary>不把坏档当空档。所有配置及身份先校验，恢复成功之前没有初始物品授予。</summary>
        public bool RestoreOrSeed(InventorySession session,out bool seed,out string error)
        {
            seed=false;error=null;snapshotParticipants.FreezeRegistration();
            try
            {
#if UNITY_EDITOR
                ConfigureIsolatedEditorStartup();
#endif
                restoring=true;
                if (requireExplicitStartup && !startupConfigured)
                {
#if UNITY_EDITOR
                    // 直接测试正式横版地图时用现有库存播种和手槽绑定，完全跳过存档路径。
                    if (Application.isPlaying &&
                        Ossastra.SideView.Slice.SideViewSliceSessionFlow.Instance == null &&
                        Ossastra.SideView.Slice.FormalSideViewScene.AllowsEditorMapPreview(gameObject.scene, mapId))
                    {
                        session.SetActiveMap(mapId);
                        editorInventoryPreview = true;
                        if (partnerMerchant) RegisterEconomy(session);
                        Diagnostic = "编辑器地图直跑：背包及已配置的角色互动仅在本次 Play 生效。";
                        seed = true;
                        return true;
                    }
#endif
                    throw new InvalidOperationException("请从标题选择存档槽后进入地图。");
                }
                sessionId=Guid.NewGuid().ToString("N");
                var actors=session.Coordinator.Characters.Select(c=>c.ActorId).ToArray();
                if(actors.Any(string.IsNullOrWhiteSpace)||actors.Distinct().Count()!=actors.Length)throw new InvalidOperationException("角色稳定ID缺失或重复");
                // 场景可没有可见商人；全局商人定义仍用于恢复跨地图的库存与补货状态。
                if(merchants==null)throw new InvalidOperationException("商人实例列表缺失");
                if(worldContainers==null||worldContainers.Any(c=>c==null||string.IsNullOrWhiteSpace(c.instanceId))||worldContainers.Select(c=>c.instanceId).Distinct().Count()!=worldContainers.Length)
                    throw new InvalidOperationException("箱子代理缺失或稳定ID重复；没有自动改写ID");
                RegisterEconomy(session);
                session.SetActiveMap(mapId);
                store=new CommerceFileSaveStore(string.IsNullOrWhiteSpace(saveDirectory)?System.IO.Path.Combine(Application.persistentDataPath,"Commerce"):saveDirectory);
                CommerceRuntimeSnapshot decoded=null;
                var loaded=store.Load(profileId,snapshot=>
                {
                    try
                    {
                        if(snapshot.PayloadSchema!=2||!Economy.MatchesDefinitionFingerprint(snapshot.DefinitionFingerprint, AddedPartnerDefinition, addedPartnerItemIds))
                            return "保存格式或商品配置指纹不匹配";
                        decoded=CommerceSnapshotCodec.Decode(snapshot.Payload);
                        if (decoded?.economy?.definitionFingerprint != snapshot.DefinitionFingerprint)
                            return "经济存档内外配置指纹不一致";
                        return ValidateSnapshot(decoded,actors);
                    }
                    catch(Exception ex){return "经济载荷损坏："+ex.Message;}
                });
                if(StartupIntent==CommerceStartupIntent.New
                    && (loaded.Status!=CommerceSaveLoadStatus.Missing||loaded.BackupAvailable))
                    throw new InvalidOperationException("新游戏槽已占用；不会覆盖已有主档或备份");
                if(StartupIntent==CommerceStartupIntent.Continue&&loaded.Status==CommerceSaveLoadStatus.Missing)
                    throw new InvalidOperationException("继续游戏槽不存在；不会按新档播种");
                if(loaded.Status==CommerceSaveLoadStatus.Invalid)throw new InvalidOperationException("存档未启用，原文件已保留："+loaded.Error);
                if(loaded.Status==CommerceSaveLoadStatus.Loaded)
                {
                    var runtimeCandidate=session.PrepareRuntimeState(decoded.inventoryRuntime,decoded.economy.inventory,out error);
                    if(runtimeCandidate==null)throw new InvalidOperationException(error);
                    if(!snapshotParticipants.TryPrepareRestore(decoded,out var sectionsCandidate,out error))throw new InvalidOperationException(error);
                    var restored=Economy.Restore(decoded.economy, AddedPartnerDefinition, addedPartnerItemIds);if(!restored.Ok)throw new InvalidOperationException(restored.Reason);
                    // Start仍在同步启动门内，尚无消费/界面订阅；这之后只发布预分配宿主引用。
                    session.PublishRuntimeState(runtimeCandidate);
                    snapshotParticipants.PublishRestore(sectionsCandidate);
                    session.SetActiveMap(mapId);
                    foreach(var target in targets.Values)
                        if(!Economy.HasMerchant(target.Id))Economy.RegisterMerchant(target.definition.Freeze(),target.Id);
                    foreach(var flag in decoded.dialogueFlags)dialogueFlags.Add(flag);
                    foreach (var id in decoded.SaveFlowerIds) flowerRevisions.Add(id, 0);
                    revision=decoded.revision;loadedSequence=loaded.Snapshot.SaveSequence;
                    Diagnostic="已恢复经济档案（尚未开放交互）";
                }
                else{seed=true;revision=1;Diagnostic="首次档案，初始化一次";}
                // 恢复已有逻辑箱时此口只重连；新地图第一次见到的箱子才原子创建并授予整箱。
                foreach(var container in worldContainers)
                {
                    if(container==null)throw new InvalidOperationException("箱子代理缺失");
                    var registered=session.RegisterWorldContainer(container.instanceId,container.mapId,container.transform.position,container.width,container.height,container.displayName,container.initialContents);
                    if(!registered.Ok)throw new InvalidOperationException(registered.Reason);
                }
                saves=new CommerceSaveCoordinator(store,profileId,sessionId,revision,loadedSequence);
                return true;
            }
            catch(Exception ex){error=Diagnostic=ex.Message;Debug.LogError("[COM-01] "+error,this);return false;}
            finally{restoring=false;}
        }
#if UNITY_EDITOR
        // 单次编辑器验证请求必须先于直跑预览判断。启动场已在编辑器中打开时，sceneLoaded 未必发出。
        public const string EditorTrialKey = "OSSASTRA.Commerce.IsolatedStartup.";
        private void ConfigureIsolatedEditorStartup()
        {
            string scenePath = UnityEditor.SessionState.GetString(EditorTrialKey + "Scene", "");
            if (string.IsNullOrEmpty(scenePath) || scenePath != gameObject.scene.path) return;
            var directory = UnityEditor.SessionState.GetString(EditorTrialKey + "Directory", "");
            var library = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "../Library")) + System.IO.Path.DirectorySeparatorChar;
            if (!requireExplicitStartup || startupConfigured || inventory == null ||
                mapId != UnityEditor.SessionState.GetString(EditorTrialKey + "Map", "") || string.IsNullOrWhiteSpace(directory) ||
                !System.IO.Path.GetFullPath(directory).StartsWith(library, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("编辑器隔离档不在本项目 Library 中，或地图、库存和启动意图冲突。");
            var intent = UnityEditor.SessionState.GetBool(EditorTrialKey + "New", false) ? CommerceStartupIntent.New : CommerceStartupIntent.Continue;
            ConfigureStartup(UnityEditor.SessionState.GetString(EditorTrialKey + "Profile", ""), directory, intent);
            UnityEditor.SessionState.SetBool(EditorTrialKey + "New", false);
            Debug.Log("[Commerce] 编辑器隔离档 " + intent + " " + new CommerceFileSaveStore(directory).PathForProfile(profileId), this);
        }
#endif
        private void RegisterEconomy(InventorySession session)
        {
            Economy=new CommerceEconomy(session.Ledger,this);
            foreach(var catalog in merchantCatalog??Array.Empty<MerchantDefinitionSO>())
            {if(catalog==null)throw new InvalidOperationException("全局商店目录缺失");Economy.RegisterDefinition(catalog.Freeze());}
            foreach(var merchant in merchants)
            {
                if(merchant==null||merchant.definition==null||string.IsNullOrWhiteSpace(merchant.Id)||targets.ContainsKey(merchant.Id))throw new InvalidOperationException("商人ID重复/缺失或模板未接入；没有自动改写ID");
                targets.Add(merchant.Id,merchant);Economy.RegisterMerchant(merchant.definition.Freeze(),merchant.Id);
            }
        }
        private string ValidateSnapshot(CommerceRuntimeSnapshot value,string[] actors)
        {
            if(value==null||value.schema!=2||value.revision<0||value.revision==long.MaxValue||value.economy==null||value.economy.merchants==null||value.inventoryRuntime==null||value.dialogueFlags==null||value.merchantIds==null||value.ownerIds==null)return "经济快照字段或版本损坏";
            if(!value.ownerIds.OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(actors.OrderBy(x=>x,StringComparer.Ordinal)))return "存档角色稳定ID与当前队伍不匹配";
            if(value.merchantIds.Any(string.IsNullOrWhiteSpace)||value.merchantIds.Distinct().Count()!=value.merchantIds.Length||!value.merchantIds.OrderBy(x=>x,StringComparer.Ordinal).SequenceEqual(value.economy.merchants.Select(m=>m.instanceId).OrderBy(x=>x,StringComparer.Ordinal)))return "商人实例索引缺失或稳定ID重复";
            foreach(var target in targets.Values)
            {var saved=value.economy.merchants.FirstOrDefault(m=>m.instanceId==target.Id);if(saved!=null&&saved.definitionId!=target.definition.definitionId)return "已保存商人ID与当前目录冲突";}
            if(value.dialogueFlags.Any(string.IsNullOrWhiteSpace)||value.dialogueFlags.Distinct().Count()!=value.dialogueFlags.Length)return "对话标记重复或缺失";
            if (value.SaveFlowerIds == null || value.SaveFlowerIds.Any(id => !ValidFlowerKey(id)) ||
                value.SaveFlowerIds.Distinct(StringComparer.Ordinal).Count() != value.SaveFlowerIds.Length)
                return "蓝花存档点身份无效或重复";
            // 先在脱离活状态的候选账本验证领域，再验证宿主字段，避免半本账被启用。
            var probe=new InventoryLedger();foreach(var definition in inventory.InventoryDefinitions)probe.Register(definition);
            using(var economy=new CommerceEconomy(probe,this))
            {
                foreach(var catalog in merchantCatalog??Array.Empty<MerchantDefinitionSO>())economy.RegisterDefinition(catalog.Freeze());
                foreach(var target in targets.Values)economy.RegisterMerchant(target.definition.Freeze(),target.Id);
                var result=economy.Restore(value.economy, AddedPartnerDefinition, addedPartnerItemIds);if(!result.Ok)return result.Reason;
            }
            var runtimeError=inventory.ValidateRuntimeState(value.inventoryRuntime,value.economy.inventory);
            if(runtimeError!=null)return runtimeError;
            return snapshotParticipants.TryPrepareRestore(value,out var prepared,out var sectionError)?null:sectionError;
        }
        public void OnInventoryReady(InventorySession session)
        {
            if(Economy==null)return;
            initialized=true;
            if(saves==null)return;
            inventory.RuntimeChanged+=MarkDirty;Economy.Changed+=MarkDirty;snapshotParticipants.Changed+=MarkDirty;
            MarkDirty();RequestSave();nextCheckpoint=Time.unscaledTime+checkpointSeconds;
        }
        private void MarkDirty()
        {
            if(restoring||!initialized||saves==null)return;
            revision=checked(revision+1);saves.MarkDirty(revision);
        }
        private void Update()
        {
            if(!uiReady&&inventoryView!=null&&inventoryView.Skin!=null&&userInterface!=null)
            {userInterface.Initialize(inventoryView,inventoryView.Skin,this);uiReady=true;}
            if(!InteractionReady)
            {
                if(uiReady)userInterface.SetPersistenceStatus(editorInventoryPreview ? Diagnostic :
                    "经济模块未启用；没有重新授予物品。\n"+Diagnostic,false);
                return;
            }
            // Both save barriers freeze the periodic simulation/checkpoint source
            // while their writer drains the captured aggregate.
            if(!closing&&!flushInProgress)
            {
                Economy.Advance(Time.deltaTime);
                if ((partnerInteraction != null && !IsPartnerSessionValid()) ||
                    (currentActor != null && inventory.Coordinator.Current?.ActorId != currentActor))
                {
                    userInterface?.Close();
                    if (currentActor != null) CloseSession();
                }
                if(saves!=null&&Time.unscaledTime>=nextCheckpoint)
                {
                    nextCheckpoint=Time.unscaledTime+checkpointSeconds;
                    if(Economy.SimulationTime>lastSavedSimulation){MarkDirty();RequestSave();}
                }
            }
            if(userInterface!=null)
            {
                var s=saves?.Status;
                if(s==null)userInterface.SetPersistenceStatus(Diagnostic,false);
                else userInterface.SetPersistenceStatus(s.HasFailure?"内存变更尚未保存；交易/背包编辑暂锁定，战斗继续。\n"+s.LastError:s.IsSaving?"经济资料保存中…":null,s.HasFailure);
            }
        }
        public CommerceRuntimeSnapshot Capture()
        {
            var economy=Economy.Capture();
            economy.dialogueFlags=dialogueFlags.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            economy.ownerKeys=inventory.Coordinator.Characters.Select(c=>c.ActorId).ToArray();
            return new CommerceRuntimeSnapshot{revision=revision,economy=economy,inventoryRuntime=inventory.CaptureRuntimeState(),dialogueFlags=economy.dialogueFlags,
                SaveFlowerIds = flowerRevisions.Keys.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
                merchantIds=economy.merchants.Select(m=>m.instanceId).OrderBy(x=>x,StringComparer.Ordinal).ToArray(),ownerIds=economy.ownerKeys,sections=snapshotParticipants.Capture()};
        }

        private static bool ValidFlowerId(string id) => !string.IsNullOrWhiteSpace(id) &&
            id.Length <= 128 && id.Trim() == id && id.IndexOf(':') < 0;

        private static bool ValidFlowerKey(string key)
        {
            int separator = key?.IndexOf(':') ?? -1;
            return separator > 0 && ValidFlowerId(key.Substring(0, separator)) &&
                ValidFlowerId(key.Substring(separator + 1));
        }

        // 地图直跑可以没有伙伴店。背包就绪即支持临时激活，不要求经济服务创建写盘会话。
        private bool FlowerReady => Ready || (IsMapPreview && isActiveAndEnabled && inventory != null && inventory.Ready);

        internal bool CanSaveFlower => FlowerReady && !closing && !flushInProgress && !finalizingPersistence &&
            ValidFlowerId(mapId) && (IsMapPreview || SaveStatus is { IsClosing: false, IsClosed: false });

        // 新激活与库存一并进入待写快照。写盘失败时保留待重试状态，表现只能看到已写出的修订。
        internal bool IsFlowerActive(string stableId) => FlowerReady && ValidFlowerId(stableId) &&
            flowerRevisions.TryGetValue(mapId + ":" + stableId, out var activatedAt) &&
            (activatedAt == 0 || SaveStatus?.PersistedRevision >= activatedAt);

        /// <summary>已开花也可再次保存。预览仅确认会话内激活，由调用方区分试玩提示。</summary>
        internal async System.Threading.Tasks.Task<bool> SaveFlowerAsync(string stableId)
        {
            if (!CanSaveFlower || !ValidFlowerId(stableId)) return false;
            string key = mapId + ":" + stableId;
            if (IsMapPreview)
            {
                flowerRevisions[key] = 0;
                return true;
            }

            // 仅在玩家再次操作时重试。恢复原保存屏障后才能接受另一个存档点。
            if (SaveStatus.HasFailure)
            {
                flushInProgress = true;
                try { if (!await RetrySaveAsync()) return false; }
                finally { flushInProgress = false; }
                if (!CanSaveFlower || !CanEditCommerce) return false;
                if (flowerRevisions.ContainsKey(key) && SaveStatus.IsSaved) return true;
            }
            if (!flowerRevisions.ContainsKey(key))
            {
                MarkDirty();
                flowerRevisions.Add(key, revision);
            }
            return await FlushBeforeSceneChangeAsync();
        }

        public void RequestSave()
        {
            if(!Ready||closing||saves==null)return;
            var snapshot=Capture();var bytes=CommerceSnapshotCodec.Encode(snapshot);
            QueueFrozenSnapshot(snapshot,bytes);
        }
        /// <summary>只有原协调器成功接受完整冻结字节后，才发布对应缓存见证；拒绝排队不得覆盖上一检查点。</summary>
        private void QueueFrozenSnapshot(CommerceRuntimeSnapshot snapshot,byte[] bytes)
        {
            var sequence=saves.RequestSave(snapshot.revision,bytes,2,snapshot.economy.definitionFingerprint);
            lifecyclePayload=bytes;lifecycleRevision=snapshot.revision;lifecycleSaveSequence=sequence;
            lastSavedSimulation=snapshot.economy.simulationTime;
        }
        /// <summary>证明当前最新已排队检查点，不证明依赖释放后的未通知瞬时资源零丢失；是否落盘由后续Flush/Close决定。</summary>
        private bool HasCurrentFrozenCheckpoint(CommerceSaveStatus status)
            =>lifecyclePayload!=null&&status!=null&&lifecycleRevision==revision&&lifecycleRevision==status.StateRevision&&lifecycleSaveSequence==status.SaveSequence;
        /// <summary>正常地图加载器必须先等待此屏障；卸载仅清表现，当前经济档落盘成功才允许切图。</summary>
        public async System.Threading.Tasks.Task<bool> FlushBeforeSceneChangeAsync()
        {
            if(!Ready||saves==null||closing||flushInProgress)
            {
                Diagnostic="换区保存未开始："+(!Ready?"会话未就绪":saves==null?"写盘协调器缺失":"已有保存屏障进行中");
                return false;
            }
            flushInProgress=true;
            try
            {
                userInterface?.Close();CloseSession();
                for(int attempt=0;attempt<4;attempt++)
                {
                    RequestSave();
                    bool flushed=await saves.FlushAsync();
                    var status=saves.Status;
                    if(flushed&&status.IsSaved)return true;
                    if(status.HasFailure||status.IsClosing||status.IsClosed)
                    {
                        Diagnostic="换区保存失败："+(status.LastError??
                            $"写盘状态不一致（closing={status.IsClosing}, closed={status.IsClosed}, revision={status.StateRevision}, persisted={status.PersistedRevision}）");
                        return false;
                    }
                }
                var latest=saves.Status;
                Diagnostic=$"换区保存失败：保存期间状态持续变化（revision={latest.StateRevision}, persisted={latest.PersistedRevision}）";
                return false;
            }
            catch(Exception ex)
            {
                Diagnostic="换区保存失败："+ex.Message;
                return false;
            }
            finally{flushInProgress=false;}
        }
        /// <summary>退出标题先冻结最新完整快照并关闭写者；失败时保持活会话供重试。</summary>
        public async System.Threading.Tasks.Task<bool> CloseForTitleAsync()
        {
            if(!Ready||saves==null||closing||flushInProgress)
            {
                Diagnostic="返回标题保存未开始："+(!Ready?"会话未就绪":saves==null?"写盘协调器缺失":flushInProgress?"换区保存屏障进行中":"已有关闭请求进行中");
                return false;
            }
            try
            {
                userInterface?.Close();CloseSession();
                // A late world callback can dirty one more revision while the writer
                // drains. Recapture the aggregate on the main thread before retrying;
                // a real disk failure still requires the explicit RetrySave path.
                for(int attempt=0;attempt<4;attempt++)
                {
                    RequestSave();
                    closing=true;
                    bool closed=await saves.CloseAsync();
                    var status=saves.Status;
                    if(closed&&status.IsClosed&&status.IsSaved)return true;
                    closing=false;
                    if(status.HasFailure||status.IsClosed)
                    {
                        Diagnostic="返回标题保存失败："+(status.LastError??
                            $"关闭状态不一致（closed={status.IsClosed}, saved={status.IsSaved}, revision={status.StateRevision}, persisted={status.PersistedRevision}）");
                        return false;
                    }
                }
                var latest=saves.Status;
                Diagnostic=$"返回标题保存失败：关闭期间状态持续变化（revision={latest.StateRevision}, persisted={latest.PersistedRevision}）";
                return false;
            }
            catch(Exception ex)
            {
                Diagnostic="返回标题保存失败："+ex.Message;
                return false;
            }
            finally{if(saves==null||!saves.Status.IsClosed)closing=false;}
        }
        public async System.Threading.Tasks.Task<bool> RetrySaveAsync()
        {
            if(!Ready||saves==null||closing||saves.Status.IsClosed)return false;
            try{MarkDirty();RequestSave();return await saves.RetryAsync();}
            catch(Exception ex){Diagnostic="重试保存失败："+ex.Message;return false;}
        }
        public void RetrySave(){_ = RetrySaveAsync();}
        public CommerceAccess Check(string actorId,string merchantId,long generation)
        {
            var actor=inventory==null?null:inventory.Coordinator.Current;
            var allowed=InteractionReady&&CanEditCommerce&&generation==sessionGeneration&&actor!=null&&actor.ActorId==actorId&&
                actor.IsAlive&&!actor.IsSimulationSuspended&&targets.TryGetValue(merchantId??"",out var target)&&
                IsSessionTargetAccessible(target, actor);
            var payment=new List<string>{"team","safe"};if(inventory!=null&&inventory.CanAccess("reserve"))payment.Add("reserve");
            return new CommerceAccess(allowed,allowed?null:"商人、距离/视线、控制会话或保存状态已失效",inventory?.Ledger?.AccessGeneration??0,payment.ToArray(),"team","team",payment.ToArray());
        }
        private bool IsSessionTargetAccessible(MerchantShop target, CharacterRoot actor) =>
            target && (target == partnerMerchant ? IsPartnerRole(target.Id) && IsPartnerSessionValid() : !editorInventoryPreview && TargetAccessible(target, actor));

        private bool TargetAccessible(MerchantShop target,CharacterRoot actor)
        {
            if(target==null||!target.isActiveAndEnabled||actor==null||target.gameObject==actor.gameObject)return false;
            var other=target.GetComponent<CharacterRoot>();if(other!=null&&!other.IsAlive)return false;
            var delta=target.transform.position-actor.transform.position;
            return Mathf.Abs(delta.y)<=.5f&&new Vector2(delta.x,delta.z).magnitude<=target.interactionRange&&MerchantLineClear(actor,target);
        }
        private static bool MerchantLineClear(CharacterRoot actor,MerchantShop target)
        {
            var origin=actor.transform.position+Vector3.up*.8f;var end=target.transform.position+Vector3.up*.8f;var delta=end-origin;
            if(delta.sqrMagnitude<.00001f)return true;
            // NPC不属于战斗SpatialTarget；只排除交互双方自己的碰撞体，墙/其他世界遮挡仍然拒绝访问。
            return !Physics.RaycastAll(origin,delta.normalized,delta.magnitude,~0,QueryTriggerInteraction.Ignore).Any(hit=>
                !hit.collider.transform.IsChildOf(actor.transform)&&!hit.collider.transform.IsChildOf(target.transform)&&CombatSpatialTarget.Find(hit.collider)==null);
        }
        public MerchantShop NearestTarget()
        {
            if(!InteractionReady||!uiReady||!CanEditCommerce)return null;
            var actor=inventory.Coordinator.Current;return targets.Values.Where(t=>t == partnerMerchant
                ? actor != t.GetComponent<CharacterRoot>() && CanOpenPartnerRole : !editorInventoryPreview && TargetAccessible(t,actor)).OrderBy(t=>(t.transform.position-actor.transform.position).sqrMagnitude).ThenBy(t=>t.Id,StringComparer.Ordinal).FirstOrDefault();
        }
        public bool OpenRole(MerchantShop target)
        {
            if (target == null || !uiReady) return false;
            if (target == partnerMerchant) return TryOpenPartnerRole();
            if (!IsTargetValid(target.Id)) return false;
            userInterface.Close();
            CloseSession();currentActor=inventory.Coordinator.Current.ActorId;currentTarget=target.Id;sessionGeneration++;
            return userInterface.OpenRoleMenu(target.Id,target.displayName,TargetScreenPosition(target.Id),target.personalShop);
        }
        public bool IsTargetValid(string targetId)=>InteractionReady&&targets.TryGetValue(targetId??"",out var target)&&
            IsSessionTargetAccessible(target,inventory.Coordinator.Current)&&
            (currentActor==null||currentActor==inventory.Coordinator.Current?.ActorId);
        public Vector2 TargetScreenPosition(string targetId)
        {
            var camera=Camera.main;return camera!=null&&targets.TryGetValue(targetId??"",out var t)?(Vector2)camera.WorldToScreenPoint(t.transform.position):new Vector2(Screen.width/2f,Screen.height/2f);
        }
        public CommerceShopPresentation OpenShop(string targetId)
        {
            if(!IsTargetValid(targetId))return new CommerceShopPresentation{available=false,reason="交互目标已经失效"};
            currentTarget=targetId;currentActor=inventory.Coordinator.Current.ActorId;quotes.Clear();return ReadShop();
        }
        public CommerceShopPresentation ReadShop()
        {
            if(currentTarget==null||!targets.TryGetValue(currentTarget,out var target)||!IsTargetValid(currentTarget))return new CommerceShopPresentation{reason="商店不可访问"};
            var state=Economy.Merchant(currentTarget);var definition=target.definition.Freeze();var status=saves?.Status;
            var balance=CanEditCommerce?Economy.Balance(currentActor,currentTarget,sessionGeneration):inventory.Ledger.Items.Where(i=>i.DefinitionId=="trade-coin"&&new[]{"team","safe","reserve"}.Contains(i.Location.ContainerId)&&inventory.CanAccess(i.Location.ContainerId)).Sum(i=>(long)i.Quantity);
            var displayName = target == partnerMerchant && definition.Id.StartsWith("sample-", StringComparison.Ordinal)
                ? target.displayName + " · SAMPLE" : target.displayName;
            return new CommerceShopPresentation{available=true,merchantId=currentTarget,displayName=displayName,reason=CanEditCommerce?null:status?.LastError,
                revision=state.revision,refreshSeconds=Math.Max(0,state.nextRefresh-Economy.SimulationTime),affordableCurrency=balance,
                currencySources="实体钱币：团队包 → 安全箱 → 当前可访问备用包",saveStatus=status==null?"仅本次 Play 生效":status.HasFailure?"保存失败：当前内存变更尚未落盘\n"+status.LastError:status.IsSaving?"保存中…":status.IsSaved?"已保存":"待保存",canRetrySave=status?.HasFailure==true,
                items=definition.Goods.Where(g=>g.BuyPrice>=0).Select(g=>{var d=inventory.Definition(g.DefinitionId);var stock=state.stock.Single(s=>s.definitionId==g.DefinitionId).quantity;
                    return new CommerceItemPresentation{definitionId=g.DefinitionId,displayName=d.displayName,description=d.description,category=d.category,rarity=d.rarity.ToString(),icon=d.icon,
                        stock=stock,width=d.width,height=d.height,maxStack=d.maxStack,unitPrice=g.BuyPrice,unitWeightGrams=d.unitWeightGrams,canBuy=stock>0,reason=stock>0?null:"暂时售罄"};}).ToArray()};
        }
        public CommerceQuotePresentation QuotePurchase(string definitionId,int quantity)=>Quote(true,definitionId,quantity);
        public CommerceQuotePresentation QuoteSale(string itemId,int quantity)=>Quote(false,itemId,quantity);
        private CommerceQuotePresentation Quote(bool buying,string id,int quantity)
        {
            if(currentActor==null||currentTarget==null)return new CommerceQuotePresentation{reason="未打开商店"};
            var result=buying?Economy.QuotePurchase(currentActor,currentTarget,id,quantity,sessionGeneration):Economy.QuoteSale(currentActor,currentTarget,id,quantity,sessionGeneration);
            if(!result.Ok)return new CommerceQuotePresentation{reason=result.Reason};
            var q=result.Quote;var token=q.QuoteId.ToString("N");quotes.Clear();quotes[token]=q;
            var max=buying?Economy.Merchant(currentTarget).stock.Single(s=>s.definitionId==id).quantity:inventory.Ledger.Find(id)?.Quantity??0;
            return new CommerceQuotePresentation{ok=true,buying=buying,token=token,definitionId=q.DefinitionId,itemId=q.ItemId,quantity=q.Quantity,maximumQuantity=max,unitPrice=q.UnitPrice,totalPrice=q.TotalPrice};
        }
        public CommerceUiResult Confirm(string quoteToken)
        {
            if(!quotes.TryGetValue(quoteToken??"",out var quote))return new CommerceUiResult(false,"报价失效，请重新选择");
            var result=Economy.Execute(new TradeCommand(quote.QuoteId,quote));
            if(result.Ok){quotes.Remove(quoteToken);RequestSave();}
            return new CommerceUiResult(result.Ok,result.Ok?$"{(quote.Direction==TradeDirection.Purchase?"购入":"售出")} {quote.Quantity} 件，合计 {quote.TotalPrice} 钱币":result.Reason);
        }
        public CommerceDialoguePresentation StartDialogue(string targetId)
        {
            if(!IsTargetValid(targetId)||!targets[targetId].personalShop)return new CommerceDialoguePresentation{reason="该目标没有角色对话"};
            if(targets[targetId].dialogue==null)return new CommerceDialoguePresentation{reason="对话内容池未配置"};
            currentTarget=targetId;currentActor=inventory.Coordinator.Current.ActorId;
            quotes.Clear();
            sessionGeneration++;
            dialogue=new CommerceDialogue(targets[targetId].dialogue.Freeze(),dialogueFlags,(key,value)=>{MarkDirty();RequestSave();});
            return PresentDialogue(dialogue.Start(targetId));
        }
        public CommerceDialoguePresentation ContinueDialogue(int choiceIndex)
        {
            if(!IsTargetValid(currentTarget))return new CommerceDialoguePresentation{reason="角色离开了交互范围"};
            if(dialogue==null)return new CommerceDialoguePresentation{reason="当前没有对话会话"};
            return PresentDialogue(dialogue.Continue(Math.Max(0,choiceIndex)));
        }
        private CommerceDialoguePresentation PresentDialogue(CommerceDialogueFrame frame)
            => new CommerceDialoguePresentation
            {
                available = frame.Ok, completed = frame.Completed, hasNext = frame.HasNext,
                isSample = frame.DefinitionId?.StartsWith("sample.", StringComparison.OrdinalIgnoreCase) == true,
                speaker = ResolveDialogueSpeaker(frame.SpeakerKey), text = frame.Text,
                choices = frame.Choices, reason = frame.Reason
            };

        private string ResolveDialogueSpeaker(string key)
        {
            string actorId = key == CommerceDialogueSO.ProtagonistSpeaker ? partnerProtagonistId
                : key == CommerceDialogueSO.PartnerSpeaker ? partnerActorId : key;
            if (!string.IsNullOrEmpty(actorId))
            {
                var actor = inventory.Coordinator.Characters.FirstOrDefault(c => c && c.ActorId == actorId);
                if (actor && !string.IsNullOrWhiteSpace(actor.Definition?.displayName)) return actor.Definition.displayName;
                if (targets.TryGetValue(actorId, out var target)) return target.displayName;
            }
            return currentTarget != null && targets.TryGetValue(currentTarget, out var fallback) ? fallback.displayName : key;
        }

        public void CloseSession()
        {
            var session = partnerInteraction;
            partnerInteraction = null;
            session?.SetMovementHold(this, false);
            dialogue?.Cancel();
            dialogue = null;
            currentTarget = currentActor = null;
            quotes.Clear();
            sessionGeneration++;
        }
        /// <summary>Unity已将enabled置false时也必须保存；只在主线程捕获，后台仍只处理不可变字节。</summary>
        private void FinalizePersistence(bool closeWriter)
        {
            if(saves==null||finalizingPersistence)return;
            if(closeWriter)closing=true;
            finalizingPersistence=true;
            string failure=null;
            try
            {
                if(initialized&&!saves.Status.IsClosed)
                {
                    try
                    {
                        // Inventory先禁用仍可只读捕获；若已销毁，只能沿用当前修订/序号精确匹配的完整检查点。
                        // 最新请求可能仍在写，不能提前要求IsSaved；下方原Flush/Close必须真实排空成功。
                        if(inventory==null||inventory.Ledger==null||Economy==null)
                        {
                            if(!HasCurrentFrozenCheckpoint(saves.Status))throw new InvalidOperationException("最后快照的库存/经济依赖已释放，且没有匹配当前修订/序号的完整检查点");
                        }
                        else
                        {
                            var snapshot=Capture();var bytes=CommerceSnapshotCodec.Encode(snapshot);
                            // Quit、Disable、Destroy可连续到来；内容未变不重复排队，内容变了即使修订相同也保存新序号。
                            if(!HasCurrentFrozenCheckpoint(saves.Status)||!lifecyclePayload.SequenceEqual(bytes))QueueFrozenSnapshot(snapshot,bytes);
                        }
                    }
                    catch(Exception error){failure="最后快照捕获失败："+error.Message;}
                }
                // 捕获失败也排空已冻结的旧请求；Close不是fire-and-forget，不能把尚未写入伪报为已关闭。
                try
                {
                    var success=(closeWriter?saves.CloseAsync():saves.FlushAsync()).GetAwaiter().GetResult();
                    if(!success||!saves.Status.IsSaved)failure=(failure==null?"":failure+"；")+"经济档写入失败："+(saves.Status.LastError??"最新修订尚未落盘");
                }
                catch(Exception error){failure=(failure==null?"":failure+"；")+"保存收口异常："+error.Message;}
                if(failure!=null)
                {
                    Diagnostic="退出保存未完成，旧主档保留："+failure;
                    if(lifecycleFailure!=Diagnostic){lifecycleFailure=Diagnostic;Debug.LogError("[COM-01] "+Diagnostic,this);}
                }
                else lifecycleFailure=null;
            }
            finally{finalizingPersistence=false;}
        }
        private void OnApplicationQuit(){FinalizePersistence(false);}
        private void OnDisable()
        {
            try
            {
                if(userInterface!=null){userInterface.Close();userInterface.SetPersistenceStatus(null,false);}
                CloseSession();
            }
            finally{FinalizePersistence(false);}
        }
        private void OnDestroy()
        {
            // 此时领域和订阅仍完整，先捕获最后变化再等待串行writer真正关闭。
            FinalizePersistence(true);
            if(inventory!=null){inventory.RuntimeChanged-=MarkDirty;inventory.ConfigureEditGate(null);}
            snapshotParticipants.Changed-=MarkDirty;snapshotParticipants.Dispose();
            if(Economy!=null){Economy.Changed-=MarkDirty;Economy.Dispose();}
        }
    }
}
