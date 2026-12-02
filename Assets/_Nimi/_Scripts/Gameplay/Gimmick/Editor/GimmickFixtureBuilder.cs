using System;
using System.Collections.Generic;
using System.Linq;
using AT.Block;
using AT.Camera.Core;
using AT.Crystal;
using AT.Player;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AT.Gimmick.Editor
{
    /// <summary>既存の検証シーンを元に、各ギミックを試せる Prefab と独立したシーンを用意します。</summary>
    internal static class GimmickFixtureBuilder
    {
        private const string Folder = "Assets/_Projects/_Prefabs/Gameplay/Block/";
        private const string Template = "Assets/_Nimi/test_gimmicks.unity";
        private const string Fixture = "Assets/_Nimi/test_gimmicks_full.unity";

        [MenuItem("Tools/AngleTrick/ギミック検証用 Prefab とシーンを作成")]
        private static void CreateFixtures()
        {
            if (Application.isPlaying)
            {
                Debug.LogWarning("検証用のアセットは Play Mode を終了してから作成してください。");
                return;
            }

            GameObject normal = AssetDatabase.LoadAssetAtPath<GameObject>(Folder + "Block_normal_base.prefab");
            if (normal == null || AssetDatabase.LoadAssetAtPath<SceneAsset>(Template) == null)
            {
                Debug.LogError("元になる通常ブロックまたは test_gimmicks シーンが見つかりません。");
                return;
            }

            Material material = normal.GetComponentInChildren<MeshRenderer>()?.sharedMaterial;
            Scene preview = EditorSceneManager.NewPreviewScene();
            GameObject stair;
            GameObject inner;
            GameObject outer;
            GameObject rotatable;
            try
            {
                stair = CreatePrefab(preview, "Block_stair", root =>
                {
                    var settings = root.AddComponent<StairBlockSettings>();
                    var properties = new SerializedObject(settings);
                    properties.FindProperty("_length").intValue = 2;
                    properties.FindProperty("_material").objectReferenceValue = material;
                    properties.ApplyModifiedPropertiesWithoutUndo();
                    StairBlockInspector.Bake(settings);
                });
                inner = CreateCurve(preview, "Block_direction_inner", material, outer: false);
                outer = CreateCurve(preview, "Block_direction_outer", material, outer: true);
                rotatable = CreatePrefab(preview, "Block_rotatable", root => root.AddComponent<BlockDragRotation>(), normal);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }

            // 生成後に追加した検証配置や設定は、同じメニューを押しても上書きしません。
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Fixture) == null)
            {
                BuildScene(normal, stair, inner, outer, rotatable);
            }

            AssetDatabase.SaveAssets();
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<SceneAsset>(Fixture);
            Debug.Log("test_gimmicks_full を開いて検証できます。回転の同乗確認は、回転ブロックを選んで開始ブロックに設定してください。");
        }

        private static GameObject CreateCurve(Scene preview, string name, Material material, bool outer)
        {
            return CreatePrefab(preview, name, root =>
            {
                var settings = root.AddComponent<CurveBlockSettings>();
                var properties = new SerializedObject(settings);
                properties.FindProperty("_outer").boolValue = outer;
                properties.FindProperty("_material").objectReferenceValue = material;
                properties.ApplyModifiedPropertiesWithoutUndo();
                string meshPath = AssetDatabase.GenerateUniqueAssetPath(Folder + name + "_mesh.asset");
                CurveBlockInspector.Bake(settings, meshPath);
            });
        }

        private static GameObject CreatePrefab(Scene preview, string name, Action<GameObject> configure, GameObject source = null)
        {
            string path = Folder + name + ".prefab";
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null)
            {
                return existing;
            }

            GameObject root;
            if (source != null)
            {
                root = (GameObject)PrefabUtility.InstantiatePrefab(source, preview);
            }
            else
            {
                root = new GameObject(name);
                SceneManager.MoveGameObjectToScene(root, preview);
            }

            root.name = name;
            configure(root);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
            if (!saved)
            {
                throw new InvalidOperationException($"Prefab を保存できませんでした。{path}");
            }

            return prefab;
        }

        private static void BuildScene(GameObject normal, GameObject stair, GameObject inner, GameObject outer, GameObject rotation)
        {
            if (!AssetDatabase.CopyAsset(Template, Fixture))
            {
                throw new InvalidOperationException("検証シーンを複製できませんでした。");
            }

            Scene scene = EditorSceneManager.OpenScene(Fixture, OpenSceneMode.Additive);
            try
            {
                PlayerClickMovement player = FindInScene<PlayerClickMovement>(scene);
                BlockConnectionStage stage = FindInScene<BlockConnectionStage>(scene);
                CrystalCollectionStage crystals = FindInScene<CrystalCollectionStage>(scene);
                BlockDragStage drag = FindInScene<BlockDragStage>(scene);
                GameObject owner = drag.gameObject;
                BlockAuthoring start = (BlockAuthoring)new SerializedObject(player).FindProperty("_startingBlock").objectReferenceValue;
                Vector3 origin = start.Pivot.position;
                Transform parent = stage.transform;

                // 床 → 階段 → 床 → 内側曲面 → 壁 → 内側曲面 → 天井の順に、接続点が実空間で一致します。
                Place(stair, parent, "Stair — floor", origin + Vector3.forward, Quaternion.identity);
                Place(normal, parent, "Upper floor", origin + new Vector3(0, 1, 5), Quaternion.identity);
                Place(inner, parent, "Inner — floor to wall", origin + new Vector3(0, 1, 6), Quaternion.identity);
                Quaternion wallFrame = Quaternion.AngleAxis(-90f, Vector3.right);
                Place(normal, parent, "Wall landing", origin + new Vector3(0, 3, 7), wallFrame);
                Place(inner, parent, "Inner — wall to ceiling", origin + new Vector3(0, 4, 7), wallFrame);
                Place(normal, parent, "Ceiling landing", origin + new Vector3(0, 5, 5), Quaternion.AngleAxis(-180f, Vector3.right));

                // 外側曲面は高い位置に置き、出口の下にある通常床や地形との干渉を避けます。
                Vector3 outerStart = origin + new Vector3(-4, 3, 0);
                Place(normal, parent, "Outer — start", outerStart - Vector3.forward, Quaternion.identity);
                Place(outer, parent, "Outer — floor to side", outerStart, Quaternion.identity);
                Place(normal, parent, "Outer — landing", outerStart + new Vector3(0, -2, 1), Quaternion.AngleAxis(90f, Vector3.right));

                Vector3 wallStair = origin + new Vector3(-7, 2, 0);
                Place(normal, parent, "Wall stair — start", wallStair + Vector3.down, wallFrame);
                Place(stair, parent, "Stair — wall", wallStair, wallFrame);
                Place(normal, parent, "Wall stair — exit", wallStair + wallFrame * new Vector3(0, 1, 4), wallFrame);
                Place(rotation, parent, "Rotation — isolated passenger test", origin + new Vector3(6, 2, 0), Quaternion.identity);

                Vector3 ceilingStair = origin + new Vector3(4, 6, 3);
                Quaternion ceilingFrame = Quaternion.AngleAxis(-180f, Vector3.right);
                Place(normal, parent, "Ceiling stair — start", ceilingStair + Vector3.forward, ceilingFrame);
                Place(stair, parent, "Stair — ceiling", ceilingStair, ceilingFrame);
                Place(normal, parent, "Ceiling stair — exit", ceilingStair + ceilingFrame * new Vector3(0, 1, 4), ceilingFrame);

                Vector3 oneWay = origin + new Vector3(-3, 4, 6);
                Place(normal, parent, "One way — start", oneWay - Vector3.forward, Quaternion.identity);
                BlockAuthoring oneWayCurve = Place(inner, parent, "Inner — one way", oneWay, Quaternion.identity);
                var curveProperties = new SerializedObject(oneWayCurve);
                curveProperties.FindProperty("_passages").GetArrayElementAtIndex(0)
                    .FindPropertyRelative("_direction").intValue = (int)PassageDirection.EntranceToExit;
                curveProperties.ApplyModifiedPropertiesWithoutUndo();
                Place(normal, parent, "One way — exit", oneWay + new Vector3(0, 2, 1), wallFrame);

                var group = new GameObject("Group — stair and curve");
                SceneManager.MoveGameObjectToScene(group, scene);
                group.transform.SetParent(parent, true);
                group.transform.position = origin + new Vector3(8, 3, 5);
                group.AddComponent<BlockDragMovement>();
                group.AddComponent<BlockDragRotation>();
                Place(stair, group.transform, "Grouped stair", group.transform.position, Quaternion.identity);
                Place(inner, group.transform, "Grouped inner curve", group.transform.position + new Vector3(0, 1, 4), Quaternion.identity);

                StageHistory history = owner.AddComponent<StageHistory>();
                BlockRotationStage orbit = owner.AddComponent<BlockRotationStage>();
                StageGimmickDebug debug = owner.AddComponent<StageGimmickDebug>();
                SetReferences(history, ("_blocks", stage), ("_player", player), ("_crystals", crystals));
                SetReferences(drag, ("_history", history));
                SetReferences(orbit, ("_blocks", stage), ("_player", player), ("_history", history));
                SetReferences(debug, ("_blocks", stage), ("_player", player), ("_drag", drag), ("_rotation", orbit), ("_history", history));

                if (new SerializedObject(stage).FindProperty("_cameraDirectionSource").objectReferenceValue is Component camera)
                {
                    SetReferences(camera, ("_trackingTarget", player.transform));
                }

                Component scope = owner.GetComponents<MonoBehaviour>().First(item => item != null && item.GetType().Name == "GameplayLifetimeScope");
                SetReferences(scope, ("_blocks", stage), ("_player", player), ("_crystals", crystals));
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene))
                {
                    throw new InvalidOperationException("検証シーンを保存できませんでした。");
                }
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        private static BlockAuthoring Place(GameObject prefab, Transform parent, string name, Vector3 pivot, Quaternion rotation)
        {
            var item = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            item.name = name;
            item.transform.rotation = rotation;
            BlockAuthoring block = item.GetComponent<BlockAuthoring>();
            item.transform.position += pivot - block.Pivot.position;
            return block;
        }

        private static void SetReferences(Component component, params (string Field, UnityEngine.Object Value)[] fields)
        {
            var serialized = new SerializedObject(component);
            foreach (var field in fields)
            {
                serialized.FindProperty(field.Field).objectReferenceValue = field.Value;
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static T FindInScene<T>(Scene scene) where T : Component => scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<T>(true)).Single();

        [MenuItem("Tools/AngleTrick/選択ブロックを検証用の開始位置に設定")]
        private static void SetStartingBlock()
        {
            if (Application.isPlaying || Selection.activeGameObject == null || Selection.activeGameObject.scene.path != Fixture)
            {
                Debug.LogWarning("編集中の test_gimmicks_full でブロックを選択してください。");
                return;
            }

            BlockAuthoring block = Selection.activeGameObject.GetComponentInParent<BlockAuthoring>();
            if (block == null)
            {
                return;
            }

            var player = new SerializedObject(FindInScene<PlayerClickMovement>(block.gameObject.scene));
            player.FindProperty("_startingBlock").objectReferenceValue = block;
            player.FindProperty("_startingSurfaceIndex").intValue = 0;
            player.ApplyModifiedProperties();
        }

        [MenuItem("Tools/AngleTrick/Play Mode の部分更新を全24視点で照合")]
        private static void CompareGraphs()
        {
            if (!Application.isPlaying)
            {
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            BlockConnectionStage stage = FindInScene<BlockConnectionStage>(scene);
            if (stage.IsPreviewing || stage.IsUpdating || FindInScene<PlayerClickMovement>(scene).IsMoving)
            {
                Debug.LogWarning("現在の操作が確定してから照合してください。");
                return;
            }

            var before = new List<string>[CameraViewKey.Count];
            for (int i = 0; i < before.Length; i++)
            {
                before[i] = ReadConnections(stage, stage.GetGraph(new CameraViewKey(i)));
            }

            stage.RebuildGraphs();
            for (int i = 0; i < before.Length; i++)
            {
                List<string> after = ReadConnections(stage, stage.GetGraph(new CameraViewKey(i)));
                if (!before[i].SequenceEqual(after))
                {
                    Debug.LogError($"部分更新と全再計算が一致しません。CameraViewKey {i}");
                    return;
                }
            }

            Debug.Log("全24視点で、接続と歩行面の代表点の遮蔽が全再計算と一致しました。");
        }

        private static List<string> ReadConnections(BlockConnectionStage stage, BlockConnectionGraph graph)
        {
            var result = new List<string>();
            foreach (BlockConnectionGraph.Connection connection in graph.EnumerateConnections())
            {
                result.Add($"{connection.First.Surface.Id}:{connection.First.HalfGridPosition}>{connection.Second.Surface.Id}:{connection.Second.HalfGridPosition}");
            }

            foreach (WalkableSurface surface in stage.Surfaces)
            {
                if (stage.TryGetSurfaceVisibility(surface.Id, graph.ViewKey, out var sample))
                {
                    result.Add($"{surface.Id}:{sample.Depth:F4}:{sample.Visible}");
                }

                foreach (SurfacePassage passage in graph.EnumeratePassagesFrom(surface))
                {
                    result.Add($"{surface.Id}>{passage.To.Id}:{passage.Kind}:{passage.Cost}:{passage.GetArrivalView(graph.ViewKey).Index}");
                }
            }

            result.Sort(StringComparer.Ordinal);
            return result;
        }
    }
}
