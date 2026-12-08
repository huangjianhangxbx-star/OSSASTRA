/* 三维构件使用同一图层入口和地图撤销。选取和修改始终绑定明确的层与轮廓身份。 */
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Ossastra.SideView.TerrainWorkshop
{
    public sealed partial class TerrainWorkshopWindow
    {
        private string pickedMeshKey, placedMeshLayer;
        private TerrainArt placedMeshArt;
        private TerrainSlot meshRuleSlot;
        private bool showMeshPicker, showMeshRules, showMissingMeshes;
        private string meshDragKey;
        private Vector3 meshDragOriginal, meshDragPosition;
        private GameObject meshStrokeRoot;
        private readonly Dictionary<string, GameObject> meshStrokeChunks = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<MeshRenderer, bool> meshStrokeHidden = new Dictionary<MeshRenderer, bool>();

        private IEnumerable<TerrainMeshInstance> SceneMeshes(TerrainLayer layer) =>
            TerrainMeshInstance.ActiveInstances.Where(instance => instance != null && instance.LayerId == layer.Id &&
                instance.transform.IsChildOf(root.transform) && instance.Renderers.Any(renderer => renderer != null));

        private TerrainArt[] LayerMeshChoices(TerrainLayer layer) =>
            ((layer.library ?? BrowserLibrary)?.items ?? Array.Empty<TerrainArt>())
                .Concat((layer.meshRules ?? Array.Empty<TerrainMeshRule>()).Where(rule => rule != null).Select(rule => rule.art))
                .Where(art => art != null).Distinct().Where(TerrainMeshLayout.SupportsArt).ToArray();

        private void DrawMeshThumbnail(Rect rect, TerrainArt art)
        {
            if (art.Image != null)
            {
                DrawDecorThumb(rect, art);
                return;
            }
            var preview = AssetPreview.GetAssetPreview(art.meshPrefab) ?? AssetPreview.GetMiniThumbnail(art.meshPrefab);
            if (preview != null) GUI.DrawTexture(rect, preview, ScaleMode.ScaleToFit);
        }

        private void DrawMeshOptions(TerrainLayer layer)
        {
            var choices = LayerMeshChoices(layer);
            var instances = root != null ? SceneMeshes(layer).ToArray() : Array.Empty<TerrainMeshInstance>();
            EditorGUILayout.LabelField($"已生成 {instances.Length} 件 · {choices.Length} 件可选模型");
            bool canChange = CanEdit && !root.frozen && !layer.locked && map.Visible(layer) &&
                IsLayerShown(layer.kind, layer.Id) && (focusedLayerId == null || focusedLayerId == layer.Id);
            using var protect = new EditorGUI.DisabledScope(!canChange);
            if (focusedLayerId == layer.Id)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button(InspectingFocusedLayer && placedMeshArt == null ? "结束构件编辑" : "选取／移动构件"))
                    {
                        placedMeshArt = null;
                        ToggleLayerInspect();
                    }
                    if (!TerrainMeshLayout.FollowsTerrain(layer.kind) && GUILayout.Button("放置一个模型"))
                        showMeshPicker = !showMeshPicker;
                }
                var selected = instances.FirstOrDefault(instance => instance.Key == pickedMeshKey);
                if (selected != null) DrawMeshInstance(layer, selected, choices);
                var keys = new HashSet<string>(instances.Select(instance => instance.Key), StringComparer.Ordinal);
                var unavailable = (map.meshEdits ?? Enumerable.Empty<TerrainMeshEdit>()).Where(edit =>
                    edit?.key?.StartsWith(layer.Id + "|", StringComparison.Ordinal) == true && !keys.Contains(edit.key)).ToArray();
                if (unavailable.Length != 0)
                {
                    showMissingMeshes = EditorGUILayout.Foldout(showMissingMeshes, $"留白与失去支撑的手调记录（{unavailable.Length}）", true);
                    if (showMissingMeshes)
                    foreach (var record in unavailable)
                        using (new EditorGUILayout.HorizontalScope())
                        {
                            string label = record.deleted ? "人为留白" : "暂无对应支撑";
                            EditorGUILayout.LabelField(label + " · " + record.key.Substring(layer.Id.Length + 1));
                            if (GUILayout.Button("恢复自动", EditorStyles.miniButton, GUILayout.Width(70)))
                                Edit("恢复自动布置", () => map.meshEdits.Remove(record));
                        }
                }
                if (showMeshPicker && !TerrainMeshLayout.FollowsTerrain(layer.kind))
                    DrawMeshPalette(choices, art =>
                    {
                        placedMeshArt = art;
                        placedMeshLayer = layer.Id;
                        captureBrush = true;
                        brush = Brush.Inspect;
                        status = "点击 Scene 把模型放在此层，Esc 结束放置。";
                    });
            }
        }

        private void DrawMeshLayerSettings(TerrainLayer layer)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                float depth = EditorGUILayout.DelayedFloatField("模型平面 Z", layer.localDepth);
                bool atmosphere = GUILayout.Toggle(layer.meshAtmosphere, "接收共同氛围", GUILayout.Width(108));
                if (depth != layer.localDepth || atmosphere != layer.meshAtmosphere)
                    Edit("配置三维图层", () =>
                    {
                        layer.spaceMode = TerrainSpaceMode.TrueDepth;
                        layer.localDepth = depth;
                        layer.meshAtmosphere = atmosphere;
                    });
            }
            showMeshRules = EditorGUILayout.Foldout(showMeshRules, "模型配置与接头", true);
            if (!showMeshRules) return;
            if (GUILayout.Button("将 Project 选中的模型收录到本层选图库"))
                status = TerrainWorkshopArtImport.ImportSelection(layer.library ?? BrowserLibrary, null, true);
            var rules = layer.meshRules ?? Array.Empty<TerrainMeshRule>();
            var allowed = TerrainMeshLayout.FollowsTerrain(layer.kind) && layer.kind != TerrainLayerKind.Body
                ? new[] { TerrainSlot.Top, TerrainSlot.Left, TerrainSlot.Right, TerrainSlot.Ceiling,
                    TerrainSlot.Convex, TerrainSlot.Concave, TerrainSlot.Cap, TerrainSlot.Attached }
                : new[] { TerrainSlot.Fill };
            if (!allowed.Contains(meshRuleSlot)) meshRuleSlot = allowed[0];
            meshRuleSlot = allowed[GUILayout.Toolbar(Array.IndexOf(allowed, meshRuleSlot), allowed.Select(MeshSlotName).ToArray())];
            var candidates = rules.Where(rule => rule != null && rule.slot == meshRuleSlot).ToArray();
            foreach (var rule in candidates)
            {
                using var card = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (rule.art != null && rule.art.meshPrefab != null)
                        DrawMeshThumbnail(GUILayoutUtility.GetRect(74, 55, GUILayout.Width(74)), rule.art);
                    using var fields = new EditorGUILayout.VerticalScope();
                    EditorGUILayout.LabelField(rule.art != null ? rule.art.name : "缺少模型", EditorStyles.boldLabel);
                    if (rule.art != null)
                    {
                        EditorGUILayout.LabelField("原始尺寸 · 世界单位", rule.art.meshSize.ToString("F2"));
                        EditorGUILayout.LabelField("轴点 · 比例", rule.art.meshPivot.ToString("F2"));
                        if (rule.art.meshPrefab != null)
                        {
                            var renderers = rule.art.meshPrefab.GetComponentsInChildren<MeshRenderer>(true);
                            EditorGUILayout.LabelField("原始渲染", $"{renderers.Length} 个 Renderer，{renderers.Sum(renderer => renderer.sharedMaterials.Length)} 个材质槽");
                            EditorGUILayout.LabelField("原始阴影",
                                string.Join("、", renderers.Select(renderer => renderer.shadowCastingMode.ToString()).Distinct()) +
                                (renderers.Any(renderer => renderer.receiveShadows) ? " · 接收阴影" : " · 无受影"));
                            if (GUILayout.Button("查看模型和材质", EditorStyles.miniButton)) Selection.activeObject = rule.art.meshPrefab;
                        }
                    }
                }
                if (!TerrainMeshLayout.SupportsArt(rule.art))
                    EditorGUILayout.HelpBox("这个图件需要有效模型、全轴正尺寸和带 MeshRenderer 的网格。", MessageType.Warning);
                EditorGUI.BeginChangeCheck();
                bool body = layer.kind == TerrainLayerKind.Body;
                bool corner = MeshSlotIsCorner(rule.slot);
                bool band = layer.kind == TerrainLayerKind.Border && !corner;
                string supportKit = body ? DrawBodySupportKit(rule.supportKit) : rule.supportKit;
                bool fit = body || band ? EditorGUILayout.Toggle(body ? "固定为逻辑方块" : "贴合有效边长", rule.fitToGrid) : rule.fitToGrid;
                float join = corner && layer.kind == TerrainLayerKind.Border ?
                    EditorGUILayout.Slider("为两侧接头预留（格）", rule.cornerJoin, 0, .49f) : rule.cornerJoin;
                float weight = EditorGUILayout.DelayedFloatField("变体权重", rule.weight);
                float spacing = body || band && fit ? rule.spacing : EditorGUILayout.DelayedFloatField("放置间距（格）", rule.spacing);
                Vector2Int extent = EditorGUILayout.Vector2IntField("支撑范围（格）", rule.extent);
                Vector3 offset = body && fit ? rule.offset : EditorGUILayout.Vector3Field("接点偏移 · 世界单位", rule.offset);
                float rotation = body && fit ? rule.rotation : EditorGUILayout.DelayedFloatField("接点旋转", rule.rotation);
                bool align = body ? rule.alignToSupport : EditorGUILayout.Toggle("沿外露边转向", rule.alignToSupport);
                if (EditorGUI.EndChangeCheck())
                    Edit("调整模型变体", () =>
                    {
                        rule.supportKit = supportKit;
                        rule.fitToGrid = fit;
                        rule.cornerJoin = join;
                        rule.weight = Mathf.Max(0, weight);
                        rule.spacing = Mathf.Max(1, spacing);
                        rule.extent = new Vector2Int(Mathf.Max(1, extent.x), Mathf.Max(1, extent.y));
                        rule.offset = offset;
                        rule.rotation = rotation;
                        rule.alignToSupport = align;
                    });
                if (GUILayout.Button("移除这个候选", EditorStyles.miniButton))
                    Edit("移除模型候选", () => layer.meshRules = rules.Where(other => other != rule).ToArray());
            }
            var available = LayerMeshChoices(layer).Where(art => !candidates.Any(rule => rule.art == art)).ToArray();
            if (available.Length == 0)
                EditorGUILayout.LabelField("本层候选来自本层专用选图库或当前主题库。");
            else
                DrawMeshPalette(available, art => Edit("添加模型候选", () =>
                    layer.meshRules = rules.Append(new TerrainMeshRule { art = art, slot = meshRuleSlot }).ToArray()));
        }

        private static bool MeshSlotIsCorner(TerrainSlot slot) => slot == TerrainSlot.Convex || slot == TerrainSlot.Concave;

        private string DrawBodySupportKit(string current)
        {
            var kits = (map.kits ?? Array.Empty<TerrainKit>())
                .Where(kit => kit != null && !string.IsNullOrEmpty(kit.Id)).ToArray();
            var ids = kits.Select(kit => kit.Id).Prepend(string.Empty).ToList();
            var labels = kits.Select(kit => kit.name).Prepend("通用（无专用候选时使用）").ToList();
            int index = ids.IndexOf(current ?? string.Empty);
            if (index < 0)
            {
                index = ids.Count;
                ids.Add(current);
                labels.Add("此地图未载入原套件");
            }
            return ids[EditorGUILayout.Popup("使用此模型的地块", index, labels.ToArray())];
        }

        private void DrawMeshPalette(TerrainArt[] choices, Action<TerrainArt> pickedArt)
        {
            if (choices.Length == 0) return;
            int columns = Mathf.Max(1, Mathf.FloorToInt((position.width - 60) / 86));
            for (int row = 0; row < choices.Length; row += columns)
            using (new EditorGUILayout.HorizontalScope())
                foreach (var art in choices.Skip(row).Take(columns))
                {
                    var rect = GUILayoutUtility.GetRect(82, 58, GUILayout.Width(82));
                    DrawMeshThumbnail(rect, art);
                    if (GUI.Button(rect, new GUIContent("", art.name), GUIStyle.none)) pickedArt(art);
                }
        }

        private static string MeshSlotName(TerrainSlot slot) => slot switch
        {
            TerrainSlot.Fill => "主体／散布",
            TerrainSlot.Top => "顶边",
            TerrainSlot.Left => "左墙",
            TerrainSlot.Right => "右墙",
            TerrainSlot.Ceiling => "底边",
            TerrainSlot.Convex => "凸角",
            TerrainSlot.Concave => "凹角",
            TerrainSlot.Attached => "顶面点缀",
            _ => "短端"
        };

        private void DrawMeshInstance(TerrainLayer layer, TerrainMeshInstance instance, TerrainArt[] choices)
        {
            var record = map.meshEdits?.FirstOrDefault(edit => edit != null && edit.key == instance.Key);
            EditorGUILayout.LabelField(instance.Art.name + " · " + MeshSlotName(instance.Slot), EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                bool locked = record?.locked == true;
                if (GUILayout.Button(locked ? "解锁本件" : "锁定本件"))
                    UpdateMeshEdit(instance.Key, "锁定模型", edit =>
                    {
                        edit.locked = !locked;
                        if (edit.locked) edit.art = instance.Art;
                    });
                using (new EditorGUI.DisabledScope(locked || instance.FixedBody))
                    if (GUILayout.Button("删除并保留空位")) UpdateMeshEdit(instance.Key, "删除模型", edit => edit.deleted = true);
                if (record != null && GUILayout.Button("恢复自动"))
                    Edit("恢复模型自动布置", () => map.meshEdits.RemoveAll(edit => edit?.key == instance.Key));
            }
            using (new EditorGUI.DisabledScope(record?.locked == true))
            {
                if (!instance.FixedBody)
                {
                    EditorGUI.BeginChangeCheck();
                    var offset = EditorGUILayout.Vector3Field("模型偏移 · 世界单位", record?.offset ?? Vector3.zero);
                    float angle = EditorGUILayout.DelayedFloatField("模型旋转", record?.rotation ?? 0);
                    if (EditorGUI.EndChangeCheck())
                        UpdateMeshEdit(instance.Key, "调整模型位置", edit => { edit.offset = offset; edit.rotation = angle; });
                }
                var variants = (layer.meshRules ?? Array.Empty<TerrainMeshRule>()).Where(rule => rule?.slot == instance.Slot)
                    .Select(rule => rule.art).Where(art => choices.Contains(art) && art != instance.Art).Distinct().ToArray();
                if (instance.Key.Contains("|stamp:")) variants = choices.Where(art => art != instance.Art).ToArray();
                DrawMeshPalette(variants, art => UpdateMeshEdit(instance.Key, "替换模型变体", edit => edit.art = art));
            }
        }

        private void UpdateMeshEdit(string key, string label, Action<TerrainMeshEdit> operation)
        {
            Edit(label, () =>
            {
                map.meshEdits ??= new List<TerrainMeshEdit>();
                var record = map.meshEdits.FirstOrDefault(edit => edit != null && edit.key == key);
                if (record == null)
                {
                    record = new TerrainMeshEdit { key = key };
                    map.meshEdits.Add(record);
                }
                operation(record);
            });
        }

        private void DrawMeshLayerScene(SceneView scene, TerrainLayer layer)
        {
            if (layer.locked || !map.Visible(layer) || !IsLayerShown(layer.kind, layer.Id)) return;
            var e = Event.current;
            int id = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.Layout && !e.alt) HandleUtility.AddDefaultControl(id);
            var selected = SceneMeshes(layer).FirstOrDefault(instance => instance.Key == pickedMeshKey);
            if (selected != null && !selected.FixedBody && placedMeshArt == null &&
                map.meshEdits?.Any(edit => edit?.key == selected.Key && edit.locked) != true)
                DrawMeshMoveHandle(selected, e);
            if (e.type == EventType.Repaint && selected != null)
            {
                var renderers = selected.Renderers.Where(renderer => renderer != null && renderer.enabled);
                Handles.DrawOutline(renderers.Select(renderer => renderer.GetInstanceID()).ToArray(), Array.Empty<int>(),
                    Color.yellow, Color.clear, .35f);
            }
            if (e.type != EventType.MouseDown || e.button != 0 || e.alt || HandleUtility.nearestControl != id) return;
            if (!placedMeshArt && SelectFocusedScenePiece(e.mousePosition, layer))
            {
                e.Use();
                scene.Repaint();
                return;
            }
            Ray ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            if (placedMeshArt != null && placedMeshLayer == layer.Id)
            {
                var plane = TerrainLayerSpace.DisplayMatrix(root.transform, layer.spaceMode == TerrainSpaceMode.TrueDepth ? layer.localDepth : 0);
                if (TerrainLayerSpace.TryAuthorPoint(plane, ray, out var local))
                {
                    string stampId = Guid.NewGuid().ToString("N");
                    Edit("放置三维模型", () => map.stamps.Add(new TerrainStamp
                    {
                        id = stampId, layer = layer.kind, layerId = layer.Id, art = placedMeshArt,
                        position = local / TerrainScale.Cell(map)
                    }));
                    pickedMeshKey = layer.Id + "|stamp:" + stampId;
                    placedMeshArt = null;
                }
            }
            else
            {
                float closest = float.PositiveInfinity;
                pickedMeshKey = null;
                foreach (var instance in SceneMeshes(layer))
                foreach (var renderer in instance.Renderers)
                    if (renderer != null && renderer.enabled && renderer.bounds.IntersectRay(ray, out float distance) && distance < closest)
                    {
                        pickedMeshKey = instance.Key;
                        closest = distance;
                    }
            }
            Repaint();
            scene.Repaint();
            e.Use();
        }

        private void DrawMeshMoveHandle(TerrainMeshInstance selected, Event e)
        {
            bool active = meshDragKey == selected.Key;
            var point = active ? meshDragPosition : selected.transform.position;
            bool release = e.rawType == EventType.MouseUp && e.button == 0;
            EditorGUI.BeginChangeCheck();
            var moved = Handles.PositionHandle(point, root.transform.rotation);
            if (EditorGUI.EndChangeCheck())
            {
                if (!active)
                {
                    meshDragOriginal = point;
                    meshDragKey = selected.Key;
                }
                meshDragPosition = moved;
            }
            if (!release || meshDragKey != selected.Key) return;
            var difference = root.transform.InverseTransformVector(meshDragPosition - meshDragOriginal);
            meshDragKey = null;
            if (difference.sqrMagnitude > .000001f)
                UpdateMeshEdit(selected.Key, "移动三维构件", edit => edit.offset += difference);
        }

        private void UpdateMeshStrokePreview()
        {
            if (!map.layers.Any(layer => layer != null && layer.presentation == TerrainPresentation.Mesh3D)) return;
            var output = root.transform.Find(TerrainWorkshopBake.OutputName);
            var baked = output == null ? new Dictionary<string, Transform>() : output.Cast<Transform>()
                .Where(child => child.name.StartsWith("模型块 ", StringComparison.Ordinal))
                .ToDictionary(child => child.name, child => child, StringComparer.Ordinal);
            var touched = new HashSet<string>(StringComparer.Ordinal);
            foreach (var chunk in TerrainMeshLayout.Chunks(TerrainMeshLayout.Solve(map, draft)))
            {
                bool visible = IsLayerShown(chunk.First().Layer.kind, chunk.Key.layerId);
                if (!visible) continue;
                string name = TerrainMeshLayout.ChunkName(chunk, TerrainWorkshopBake.MeshAssetIdentity);
                touched.Add(name);
                if (baked.ContainsKey(name) || meshStrokeChunks.ContainsKey(name)) continue;
                if (meshStrokeRoot == null)
                {
                    meshStrokeRoot = new GameObject("工坊 · 三维笔刷预览") { hideFlags = HideFlags.HideAndDontSave };
                    meshStrokeRoot.transform.SetParent(root.transform, false);
                }
                var staging = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
                staging.transform.SetParent(meshStrokeRoot.transform, false);
                foreach (var placement in chunk)
                {
                    var instance = UnityEngine.Object.Instantiate(placement.Art.meshPrefab, staging.transform, false);
                    instance.hideFlags = HideFlags.HideAndDontSave;
                    TerrainMeshInstance.Bind(instance, placement, false);
                }
                meshStrokeChunks.Add(name, staging);
            }
            foreach (var pair in meshStrokeChunks.Where(pair => !touched.Contains(pair.Key)).ToArray())
            {
                UnityEngine.Object.DestroyImmediate(pair.Value);
                meshStrokeChunks.Remove(pair.Key);
            }
            foreach (var pair in baked)
            foreach (var renderer in pair.Value.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer == null) continue;
                if (!meshStrokeHidden.TryGetValue(renderer, out bool wasHidden))
                {
                    wasHidden = renderer.forceRenderingOff;
                    meshStrokeHidden.Add(renderer, wasHidden);
                }
                renderer.forceRenderingOff = wasHidden || !touched.Contains(pair.Key);
            }
        }

        private void ClearMeshStrokePreview()
        {
            meshDragKey = null;
            if (meshStrokeRoot != null) UnityEngine.Object.DestroyImmediate(meshStrokeRoot);
            meshStrokeRoot = null;
            meshStrokeChunks.Clear();
            foreach (var pair in meshStrokeHidden)
                if (pair.Key != null) pair.Key.forceRenderingOff = pair.Value;
            meshStrokeHidden.Clear();
        }
    }
}
