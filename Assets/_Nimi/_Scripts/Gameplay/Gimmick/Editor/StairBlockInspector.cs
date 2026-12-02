using System.Collections.Generic;
using AT.Block;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AT.Gimmick.Editor
{
    [CustomEditor(typeof(StairBlockSettings))]
    public sealed class StairBlockInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (GUILayout.Button("階段のモデルと接続点を生成"))
                {
                    Bake((StairBlockSettings)target);
                }
            }
        }

        public static void Bake(StairBlockSettings settings)
        {
            if (settings.Generated != null)
            {
                Undo.DestroyObjectImmediate(settings.Generated.gameObject);
            }

            Transform generated = CreatePoint("Generated stair", settings.transform, Vector3.zero);
            int width = settings.Width;
            int length = settings.Length;
            int rise = settings.Rise;
            int count = settings.Steps;
            float centeredX = (width - 1) * 0.5f;

            Collider lower = CreateStep("Entrance landing", generated, settings.Material, width, 0f, -0.5f, 0.5f);
            Collider upper = CreateStep("Exit landing", generated, settings.Material, width, rise, length + 0.5f, length + 1.5f);
            Transform entrance = CreatePoint("Entrance", generated, new Vector3(centeredX, 0f, 0f));
            Transform exit = CreatePoint("Exit", generated, new Vector3(centeredX, rise, length + 1f));
            var lowerPorts = new List<Transform>();
            var upperPorts = new List<Transform>();
            for (int x = 0; x < width; x++)
            {
                lowerPorts.Add(CreatePoint($"Entrance port {x + 1}", generated, new Vector3(x, 0f, -0.5f)));
                upperPorts.Add(CreatePoint($"Exit port {x + 1}", generated, new Vector3(x, rise, length + 1.5f)));
            }

            var path = new List<Transform>();
            for (int step = 0; step < count; step++)
            {
                float previousHeight = (float)rise * step / count;
                float nextHeight = (float)rise * (step + 1) / count;
                float startZ = 0.5f + (float)length * step / count;
                float endZ = 0.5f + (float)length * (step + 1) / count;
                CreateStep($"Tread {step + 1}", generated, settings.Material, width, nextHeight, startZ, endZ);

                // 踏面の端で段を上がり、次の踏面の高さに足元を置きます。逆方向では同じ点を逆順に通ります。
                path.Add(CreatePoint($"Step {step + 1} bottom", generated, new Vector3(centeredX, previousHeight, startZ)));
                path.Add(CreatePoint($"Step {step + 1} top", generated, new Vector3(centeredX, nextHeight, startZ)));
            }

            var authoring = new SerializedObject(settings.GetComponent<BlockAuthoring>());
            authoring.FindProperty("_pivot").objectReferenceValue = settings.transform;
            authoring.FindProperty("_occupiedCells").boundsIntValue = new BoundsInt(0, 0, 0, width, rise + 1, length + 2);
            SerializedProperty surfaces = authoring.FindProperty("_surfaces");
            surfaces.arraySize = 2;
            ConfigureSurface(surfaces.GetArrayElementAtIndex(0), entrance, lower, lowerPorts);
            ConfigureSurface(surfaces.GetArrayElementAtIndex(1), exit, upper, upperPorts);
            SerializedProperty passages = authoring.FindProperty("_passages");
            passages.arraySize = 1;
            SerializedProperty passage = passages.GetArrayElementAtIndex(0);
            passage.FindPropertyRelative("_kind").intValue = (int)PassageKind.Stair;
            passage.FindPropertyRelative("_entrance").intValue = 0;
            passage.FindPropertyRelative("_exit").intValue = 1;
            passage.FindPropertyRelative("_direction").intValue = (int)settings.Direction;
            passage.FindPropertyRelative("_speedMultiplier").floatValue = settings.SpeedMultiplier;
            passage.FindPropertyRelative("_traversalCost").floatValue = rise + length;
            SetTransforms(passage.FindPropertyRelative("_waypoints"), path);
            authoring.ApplyModifiedProperties();

            var component = new SerializedObject(settings);
            component.FindProperty("_generated").objectReferenceValue = generated;
            component.ApplyModifiedProperties();
        }

        internal static void ConfigureSurface(SerializedProperty surface, Transform anchor, Collider collider,
            List<Transform> ports, WalkableSurfaceType type = WalkableSurfaceType.Stair)
        {
            surface.FindPropertyRelative("_anchor").objectReferenceValue = anchor;
            surface.FindPropertyRelative("_collider").objectReferenceValue = collider;
            surface.FindPropertyRelative("_type").intValue = (int)type;
            surface.FindPropertyRelative("_isWalkable").boolValue = true;
            SetTransforms(surface.FindPropertyRelative("_ports"), ports);
        }

        private static void SetTransforms(SerializedProperty array, List<Transform> values)
        {
            array.arraySize = values.Count;
            for (int index = 0; index < values.Count; index++)
            {
                array.GetArrayElementAtIndex(index).objectReferenceValue = values[index];
            }
        }

        internal static Transform CreatePoint(string name, Transform parent, Vector3 position)
        {
            var point = new GameObject(name);
            AttachGeneratedObject(point, parent);
            point.transform.localPosition = position;
            point.transform.localRotation = Quaternion.identity;
            point.transform.localScale = Vector3.one;
            return point.transform;
        }

        private static Collider CreateStep(string name, Transform parent, Material material, int width, float height,
            float startZ, float endZ)
        {
            GameObject step = GameObject.CreatePrimitive(PrimitiveType.Cube);
            AttachGeneratedObject(step, parent);
            step.name = name;
            step.transform.localPosition = new Vector3((width - 1) * 0.5f, (height - 1f) * 0.5f, (startZ + endZ) * 0.5f);
            step.transform.localRotation = Quaternion.identity;
            step.transform.localScale = new Vector3(width, height + 1f, endZ - startZ);
            if (material != null)
            {
                step.GetComponent<MeshRenderer>().sharedMaterial = material;
            }

            return step.GetComponent<Collider>();
        }

        internal static void AttachGeneratedObject(GameObject child, Transform parent)
        {
            if (child.scene != parent.gameObject.scene)
            {
                SceneManager.MoveGameObjectToScene(child, parent.gameObject.scene);
            }

            Undo.RegisterCreatedObjectUndo(child, "Generate block geometry");
            Undo.SetTransformParent(child.transform, parent, "Generate block geometry");
            Undo.RecordObject(child.transform, "Place block geometry");
        }
    }
}
