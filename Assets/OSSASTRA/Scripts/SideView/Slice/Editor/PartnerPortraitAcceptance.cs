/*
 * 正式标题到角色立绘的 Play 验收。先隔离档位，再走现有输入、对话、交易和门。
 */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Ossastra.Characters;
using Ossastra.Commerce.Presentation;
using Ossastra.Commerce.Runtime;
using Ossastra.WorldRendering.SideView;
using Ossastra.SideViewWorld;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Ossastra.SideView.Slice.Editor
{
    [InitializeOnLoad]
    internal static class PartnerPortraitAcceptance
    {
        private const string Armed = "OSSASTRA.PortraitAcceptance.Armed";
        private const string DirectMap = "OSSASTRA.PortraitAcceptance.DirectMap";
        private const string Previous = "OSSASTRA.PortraitAcceptance.Previous";
        private const string Result = "OSSASTRA.PortraitAcceptance.Result";
        private static IEnumerator<Func<bool>> steps;
        private static Func<bool> waiting;
        private static double deadline;
        private static Keyboard keyboard;

        static PartnerPortraitAcceptance()
        {
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += change =>
            {
                if (!SessionState.GetBool(Armed, false)) return;
                if (change == PlayModeStateChange.EnteredPlayMode)
                    deadline = EditorApplication.timeSinceStartup + 18;
                if (change == PlayModeStateChange.EnteredEditMode)
                {
                    SessionState.EraseBool(Armed);
                    SessionState.EraseBool(DirectMap);
                    var previous = SessionState.GetString(Previous, "");
                    EditorSceneManager.playModeStartScene = string.IsNullOrEmpty(previous)
                        ? null : AssetDatabase.LoadAssetAtPath<SceneAsset>(previous);
                    SessionState.EraseString(Previous);
                }
            };
        }

        [MenuItem("OSSASTRA/交互/自动验证芙蕾立绘")]
        private static void Begin() => Begin(false);

        [MenuItem("OSSASTRA/交互/自动验证地图直跑立绘")]
        private static void BeginDirect() => Begin(true);

        private static void Begin(bool directMap)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || SceneManager.GetActiveScene().isDirty) return;
            var start = AssetDatabase.LoadAssetAtPath<SceneAsset>(
                directMap ? SliceSceneCatalog.Tut01ScenePath : SliceSceneCatalog.TitleScenePath);
            Require(start != null, "验证入口缺失");
            SessionState.SetBool(DirectMap, directMap);
            SessionState.SetBool(Armed, true);
            SessionState.SetString(Result, "运行中");
            var previous = SessionState.GetBool("UIX.Portrait.OwnPlay", false)
                ? SessionState.GetString("UIX.Portrait.PreviousPlayStart", "")
                : AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene);
            SessionState.EraseBool("UIX.Portrait.OwnPlay");
            SessionState.EraseString("UIX.Portrait.PreviousPlayStart");
            SessionState.SetString(Previous, previous);
            EditorSceneManager.playModeStartScene = start;
            EditorApplication.isPlaying = true;
        }

        private static void Tick()
        {
            if (!EditorApplication.isPlaying || !SessionState.GetBool(Armed, false)) return;
            if (deadline <= 0) deadline = EditorApplication.timeSinceStartup + 18;
            try
            {
                if (EditorApplication.timeSinceStartup > deadline)
                    throw new InvalidOperationException("等待验收步骤超时，当前场景 " + SceneManager.GetActiveScene().name +
                        "，状态 " + SideViewSliceSessionFlow.Instance?.Status);
                if (waiting != null && !waiting()) return;
                steps ??= SessionState.GetBool(DirectMap, false) ? VerifyDirectMap() : Verify();
                if (!steps.MoveNext()) { Finish(null); return; }
                waiting = steps.Current;
                deadline = EditorApplication.timeSinceStartup + 18;
            }
            catch (Exception error) { Finish(error); }
        }

        private static IEnumerator<Func<bool>> Verify()
        {
            var flow = SideViewSliceSessionFlow.Instance;
            yield return () => (flow = SideViewSliceSessionFlow.Instance) != null && flow.AtTitle;
            var folder = Path.Combine(Path.GetTempPath(), "OSSASTRA-UIX-PORTRAIT-" + Guid.NewGuid().ToString("N"));
            Require(flow.ConfigureValidationDirectory(folder) && flow.SaveDirectory == folder, "隔离档失败");
            Require(flow.StartNew(flow.InspectSlots().First().ProfileId), "标题新建隔离档失败");
            Log("隔离档 " + folder);
            yield return () => Ready(SliceSceneCatalog.Tut01ScenePath);
            var commerce = Object.FindObjectOfType<CommerceService>();
            var party = commerce.inventory.Coordinator;
            var main = party.Characters.Single(actor => actor.ActorId == "temporary-a");
            var partner = party.Characters.Single(actor => actor.ActorId == "temporary-b");
            var ui = commerce.userInterface;
            Require(ui != null, "交易界面未装配");
            Require(commerce.SavePath.StartsWith(folder, StringComparison.OrdinalIgnoreCase), "当前存档路径未经隔离");
            keyboard = InputSystem.AddDevice<Keyboard>();
            PairNear(party, main, partner);
            yield return Frames(6);
            Require(commerce.CanOpenPartnerRole, "入口配对不可交互");
            var near = partner.transform.position;
            partner.GetComponent<CharacterMovement>().Teleport(near + Vector3.right * 8f);
            Physics.SyncTransforms();
            Require(!commerce.CanOpenPartnerRole, "超出横向距离仍然可交互");
            partner.GetComponent<CharacterMovement>().Teleport(near);
            Physics.SyncTransforms();
            yield return Frames(3);
            yield return Pulse(Key.J);
            yield return () => ui.IsOpen && SideViewPortraitBlur.LastRenderedFrame >= 0;
            Require(ui.TargetId == "merchant:florecia-personal" && party.Current.GetComponent<CharacterInputHandler>().InventoryCaptured, "主控打开身份或捕获错误");
            Require(Object.FindObjectOfType<CharacterPortraitView>()?.HasSpine == true, "运行中没有有效的 Spine 立绘");
            int rendered = SideViewPortraitBlur.LastRenderedFrame;
            var clock = Time.time;
            yield return Frames(7);
            Require(Time.time > clock && SideViewPortraitBlur.LastRenderedFrame > rendered, "世界或实时模糊未推进");
            yield return Seconds(.23f);
            SaveShot("01-主角触发");
            yield return Frames(4);
            ui.OpenTargetDialogue();
            Require(ui.IsDialogueOpen, "对话页未开放");
            yield return Frames(3);
            Require(ui.TryConfirmInteraction(), "对话确认未消费");
            yield return Frames(4);
            SaveShot("02-主角回应");
            yield return Frames(4);
            for (int stage = 0; stage < 3; stage++)
            {
                Require(ui.TryConfirmInteraction(), "对话未正常推进");
                yield return Frames(3);
            }
            var choice = Object.FindObjectsOfType<UnityEngine.UI.Button>().Single(row => row.name == "Choice0");
            choice.onClick.Invoke();
            Require(commerce.Capture().dialogueFlags.Contains("sample.dialogue.choiceA"), "对话选择未进入原标记账本");
            yield return Frames(3);
            yield return Pulse(Key.Escape);
            yield return () => ui.IsOpen && !ui.IsDialogueOpen;
            yield return Pulse(Key.Escape);
            yield return () => !ui.IsOpen && !party.Current.GetComponent<CharacterInputHandler>().InventoryCaptured;
            Require(party.Current == main && SideViewPortraitBlur.LastRenderedFrame < 0, "退出后未归还主控或模糊");
            Log("主角 J、实际 Spine、世界和模糊逐帧、对话与两层 Esc 通过");

            PairNear(party, partner, main);
            yield return Frames(6);
            yield return Pulse(Key.J);
            yield return () => ui.IsOpen;
            Require(ui.TargetId == "merchant:florecia-personal" && party.Current == partner, "芙蕾主控所见错误");
            yield return Seconds(.23f);
            SaveShot("03-芙蕾触发");
            var authored = Resources.Load<CharacterPortraitProfile>("Commerce/FreyciaInteractionPortrait");
            Require(authored != null, "没有独立取景 Profile");
            var alternate = Object.Instantiate(authored);
            try
            {
                alternate.cropSize = new Vector2(590, 630);
                alternate.scale = .73f;
                ui.ConfigurePartnerPortrait(alternate);
                yield return Frames(4);
                SaveShot("05-半身取景");
                yield return Frames(4);
            }
            finally
            {
                ui.ConfigurePartnerPortrait(authored);
                Object.Destroy(alternate);
            }
            ui.OpenTargetShop();
            yield return () => ui.IsTrading && commerce.ReadShop().available;
            var store = commerce.ReadShop();
            Require(store.merchantId == "merchant:florecia-personal" && store.items.Length == 3, "原个人店或货架未绑定");
            Require(!commerce.QuotePurchase("missing",1).ok, "非法商品报价应拒绝");
            if (store.affordableCurrency < store.items[0].unitPrice)
            {
                var grant = commerce.inventory.Ledger.Grant("safe", "trade-coin", 30);
                if (!grant.Ok) grant = commerce.inventory.Ledger.Grant("reserve", "trade-coin", 30);
                Require(grant.Ok, "隔离档补测试钱币失败：" + grant.Reason);
            }
            // 新槽的团队包正好塞满。仅在隔离档内将原始补给挪到既有容器，留出成交所需格子。
            var ledger = commerce.inventory.Ledger;
            foreach (var initial in ledger.Items.Where(row => row.Location.ContainerId == "team" &&
                row.DefinitionId != "trade-coin"))
            {
                var moved = ledger.Transfer(ledger.Plan(initial.Id, "external"));
                Require(moved.Ok, "隔离档预留测试空间失败：" + moved.Reason);
            }
            var buy = commerce.QuotePurchase(store.items[0].definitionId, 1);
            Require(buy.ok, "芙蕾主控买入报价失败：" + buy.reason);
            var purchased = commerce.Confirm(buy.token);
            Require(purchased.ok, "芙蕾主控真实买入失败：" + purchased.message);
            var item = commerce.inventory.Ledger.Items.First(row =>
                row.DefinitionId == store.items[0].definitionId && row.Location.ContainerId == "team");
            var sale = commerce.QuoteSale(item.Id, 1);
            Require(sale.ok, "出售报价失败：" + sale.reason);
            var sold = commerce.Confirm(sale.token);
            Require(sold.ok, "真实出售失败：" + sold.message);
            yield return Frames(5);
            SaveShot("04-芙蕾个人店");
            yield return Frames(4);
            yield return Pulse(Key.Escape);
            yield return () => ui.IsOpen && !ui.IsTrading;
            yield return Pulse(Key.Escape);
            yield return () => !ui.IsOpen && !party.Current.GetComponent<CharacterInputHandler>().InventoryCaptured;
            Require(party.Current == partner, "芙蕾退出后控制发生变化");
            Log("芙蕾 J、原店铺、无效商品拒绝、真实买卖与返页通过");
            PairNear(party, main, partner);
            yield return Frames(6);
            yield return Pulse(Key.J);
            yield return () => ui.IsOpen;
            ui.OpenTargetShop();
            yield return () => ui.IsTrading;
            var secondPurchase = commerce.QuotePurchase(store.items[0].definitionId, 1);
            Require(secondPurchase.ok && commerce.Confirm(secondPurchase.token).ok,
                "主角实控未能在同一店铺买入：" + secondPurchase.reason);
            ui.Close();
            Log("主角实控在同店买入通过");

            var gate = Object.FindObjectsOfType<SideViewTransitionGate>().Single(row =>
                row.destinationScenePath == SliceSceneCatalog.Tut02ScenePath && row.gateId == "Tut_01:left3");
            party.Current.GetComponent<CharacterMovement>().Teleport(gate.transform.position - Vector3.up * 1.36f);
            Physics.SyncTransforms();
            yield return () => Ready(SliceSceneCatalog.Tut02ScenePath);
            var next = Object.FindObjectOfType<CommerceService>();
            Require(next != commerce && next.userInterface != null && !next.userInterface.IsOpen &&
                SideViewPortraitBlur.LastRenderedFrame < 0, "跨场旧界面或背景未释放");
            Require(next.Capture().dialogueFlags.Contains("sample.dialogue.choiceA"), "跨场未读回对话标记");
            Log("现有实体门跨入 Tut_02，Commerce 恢复且旧 UI 清理通过");
        }

        private static IEnumerator<Func<bool>> VerifyDirectMap()
        {
            CommerceService commerce = null;
            yield return () => SceneManager.GetActiveScene().path == SliceSceneCatalog.Tut01ScenePath &&
                (commerce = Object.FindObjectOfType<CommerceService>()) != null && commerce.inventory.Ready;
            Require(SideViewSliceSessionFlow.Instance == null && !commerce.Ready && commerce.SaveStatus == null &&
                commerce.SavePath == null && commerce.Economy != null, "地图直跑没有建立独立内存交易会话");

            var party = commerce.inventory.Coordinator;
            var protagonist = party.Characters.Single(actor => actor.ActorId == "temporary-a");
            var partner = party.Characters.Single(actor => actor.ActorId == "temporary-b");
            var ui = commerce.userInterface;
            Require(ui != null, "缺少角色交互 UI");
            keyboard = InputSystem.AddDevice<Keyboard>();
            foreach (var current in new[] { protagonist, partner })
            {
                PairNear(party, current, current == protagonist ? partner : protagonist);
                yield return Frames(6);
                Require(commerce.CanOpenPartnerRole, "直跑缺少互动提示或不可交互");
                yield return Pulse(Key.J);
                yield return () => ui.IsOpen && SideViewPortraitBlur.LastRenderedFrame >= 0;
                Require(ui.TargetId == "merchant:florecia-personal" && party.Current == current &&
                    Object.FindObjectOfType<CharacterPortraitView>()?.HasSpine == true, "直跑未显示实际角色立绘");
                ui.OpenTargetDialogue();
                Require(ui.IsDialogueOpen, "直跑对话没打开");
                yield return Frames(3);
                yield return Pulse(Key.Escape);
                yield return () => ui.IsOpen && !ui.IsDialogueOpen;
                ui.OpenTargetShop();
                yield return () => ui.IsTrading;
                var shop = commerce.ReadShop();
                Require(shop.available && shop.items.Length > 0 && !shop.canRetrySave, "直跑个人店没有有效货架");
                if (current == partner)
                {
                    var firstItem = shop.items[0];
                    var ledger = commerce.inventory.Ledger;
                    if (shop.affordableCurrency < firstItem.unitPrice)
                        Require(ledger.Grant("safe", "trade-coin", (int)firstItem.unitPrice).Ok, "直跑测试钱币未放入安全箱");
                    foreach (var initial in ledger.Items.Where(row => row.Location.ContainerId == "team"))
                        Require(ledger.Transfer(ledger.Plan(initial.Id, "external")).Ok, "直跑测试团队包未腾出格子");
                    var quote = commerce.QuotePurchase(firstItem.definitionId, 1);
                    Require(quote.ok, "直跑买入报价失败：" + quote.reason);
                    Require(commerce.Confirm(quote.token).ok, "直跑成交失败");
                    Require(commerce.SaveStatus == null && commerce.SavePath == null, "直跑成交访问了正式档案");
                }
                yield return Frames(3);
                yield return Pulse(Key.Escape);
                yield return () => ui.IsOpen && !ui.IsTrading;
                yield return Pulse(Key.Escape);
                yield return () => !ui.IsOpen && !current.GetComponent<CharacterInputHandler>().InventoryCaptured;
                Require(SideViewPortraitBlur.LastRenderedFrame < 0 && party.Current == current, "直跑退出后界面或主控异常");
            }
            Log("直跑双向 J、Spine/模糊、对话、内存成交、档案隔离与退出通过");
        }

        private static bool Ready(string path)
        {
            if (SceneManager.GetActiveScene().path != path || SideViewTransitionRuntime.Instance?.Busy == true) return false;
            var service = Object.FindObjectOfType<CommerceService>();
            return service != null && service.Ready && service.inventory.Ready;
        }

        private static void PairNear(CharacterControlCoordinator party, Ossastra.Characters.CharacterRoot current, Ossastra.Characters.CharacterRoot other)
        {
            Require(party.TryRestoreControl(current.ActorId), "切换主控失败");
            var anchor = Object.FindObjectsOfType<SideViewSliceAnchor>().Single(row => row.anchorId == SliceSceneCatalog.OpeningAnchorId);
            current.GetComponent<CharacterMovement>().Teleport(anchor.firstActorPosition);
            other.GetComponent<CharacterMovement>().Teleport(anchor.firstActorPosition + Vector3.right * 1.05f);
            Physics.SyncTransforms();
        }

        private static Func<bool> Pulse(Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            var frame = Time.frameCount + 2;
            var released = false;
            return () =>
            {
                if (Time.frameCount < frame) return false;
                if (released) return true;
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                released = true;
                frame = Time.frameCount + 2;
                return false;
            };
        }

        private static Func<bool> Frames(int count)
        {
            var end = Time.frameCount + count;
            return () => Time.frameCount >= end;
        }

        private static Func<bool> Seconds(float count)
        {
            float end = Time.unscaledTime + count;
            return () => Time.unscaledTime >= end;
        }

        private static void SaveShot(string name)
        {
            const string path = "Reports/UIX-PORTRAIT-01";
            Directory.CreateDirectory(path);
            ScreenCapture.CaptureScreenshot(Path.Combine(path, name + ".png"));
        }

        private static void Require(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }

        private static void Log(string message) => Debug.Log("[UIX-PORTRAIT-01] " + message);

        private static void Finish(Exception error)
        {
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            keyboard = null;
            steps?.Dispose();
            steps = null;
            waiting = null;
            deadline = 0;
            SessionState.SetString(Result, error?.Message ?? "通过");
            if (error == null) Log("PASS");
            else Debug.LogException(error);
            EditorApplication.isPlaying = false;
        }
    }
}
