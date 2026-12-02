using System.Collections.Generic;
using AT.Block;
using UnityEditor;
using UnityEngine;

namespace AT.Gimmick.Editor
{
    [CustomEditor(typeof(CurveBlockSettings))]
    public sealed class CurveBlockInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            {
                if (!GUILayout.Button("曲面のモデルと接続点を生成"))
                {
                    return;
                }

                string path = EditorUtility.SaveFilePanelInProject("曲面メッシュの保存", "CurveMesh", "asset", "曲面専用のメッシュを保存します。");
                if (!string.IsNullOrEmpty(path))
                {
                    Bake((CurveBlockSettings)target, AssetDatabase.GenerateUniqueAssetPath(path));
                }
            }
        }

        public static void Bake(CurveBlockSettings settings, string meshPath)
        {
            Mesh mesh = CreateMesh(settings);
            AssetDatabase.CreateAsset(mesh, meshPath);
            if (settings.Generated != null)
            {
                Undo.DestroyObjectImmediate(settings.Generated.gameObject);
            }

            Transform parent = StairBlockInspector.CreatePoint("Generated curve", settings.transform, Vector3.zero);
            Transform geometry = StairBlockInspector.CreatePoint("Arc", parent, Vector3.zero);
            Undo.AddComponent<MeshFilter>(geometry.gameObject).sharedMesh = mesh;
            Undo.AddComponent<MeshRenderer>(geometry.gameObject).sharedMaterial = settings.Material;
            Undo.AddComponent<MeshCollider>(geometry.gameObject).sharedMesh = mesh;

            Quaternion exitFrame = Quaternion.AngleAxis(90f, settings.Axis);
            Transform entrance = StairBlockInspector.CreatePoint("Entrance", parent, settings.Entrance);
            Transform exit = StairBlockInspector.CreatePoint("Exit", parent, settings.Exit);
            exit.localRotation = exitFrame;
            Transform center = StairBlockInspector.CreatePoint("Arc center", parent, settings.Center);
            Collider first = CreateLanding(entrance, settings, -0.25f, out List<Transform> firstPorts);
            Collider second = CreateLanding(exit, settings, 0.25f, out List<Transform> secondPorts);

            var block = new SerializedObject(settings.GetComponent<BlockAuthoring>());
            block.FindProperty("_pivot").objectReferenceValue = settings.transform;
            int minimumY = settings.Outer ? -settings.Radius - 1 : 0;
            block.FindProperty("_occupiedCells").boundsIntValue = new BoundsInt(0, minimumY, 0, settings.Width, settings.Radius + 2, settings.Radius + 1);
            WalkableSurfaceType type = settings.Outer ? WalkableSurfaceType.OuterCurve : WalkableSurfaceType.InnerCurve;
            SerializedProperty surfaces = block.FindProperty("_surfaces");
            surfaces.arraySize = 2;
            StairBlockInspector.ConfigureSurface(surfaces.GetArrayElementAtIndex(0), entrance, first, firstPorts, type);
            StairBlockInspector.ConfigureSurface(surfaces.GetArrayElementAtIndex(1), exit, second, secondPorts, type);
            SerializedProperty passages = block.FindProperty("_passages");
            passages.arraySize = 1;
            SerializedProperty passage = passages.GetArrayElementAtIndex(0);
            passage.FindPropertyRelative("_entrance").intValue = 0;
            passage.FindPropertyRelative("_exit").intValue = 1;
            passage.FindPropertyRelative("_kind").intValue = (int)(settings.Outer ? PassageKind.OuterCurve : PassageKind.InnerCurve);
            passage.FindPropertyRelative("_direction").intValue = (int)settings.Direction;
            passage.FindPropertyRelative("_arcCenter").objectReferenceValue = center;
            passage.FindPropertyRelative("_alignCamera").boolValue = settings.AlignCamera;
            passage.FindPropertyRelative("_speedMultiplier").floatValue = settings.SpeedMultiplier;
            passage.FindPropertyRelative("_traversalCost").floatValue = settings.Radius * Mathf.PI * 0.5f;
            passage.FindPropertyRelative("_waypoints").arraySize = 0;
            block.ApplyModifiedProperties();

            var authoring = new SerializedObject(settings);
            authoring.FindProperty("_generated").objectReferenceValue = parent;
            authoring.ApplyModifiedProperties();
        }

        private static Collider CreateLanding(Transform anchor, CurveBlockSettings settings, float offset, out List<Transform> ports)
        {
            GameObject landing = GameObject.CreatePrimitive(PrimitiveType.Cube);
            landing.name = "Landing";
            StairBlockInspector.AttachGeneratedObject(landing, anchor);
            landing.transform.localPosition = new Vector3(0f, -0.125f, offset);
            landing.transform.localRotation = Quaternion.identity;
            landing.transform.localScale = new Vector3(settings.Width, 0.25f, 0.5f);
            if (settings.Material != null)
            {
                landing.GetComponent<MeshRenderer>().sharedMaterial = settings.Material;
            }

            ports = new List<Transform>();
            for (int x = 0; x < settings.Width; x++)
            {
                float portX = x - (settings.Width - 1) * 0.5f;
                ports.Add(StairBlockInspector.CreatePoint($"Port {x + 1}", anchor, new Vector3(portX, 0f, offset * 2f)));
            }

            return landing.GetComponent<Collider>();
        }

        private static Mesh CreateMesh(CurveBlockSettings settings)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            const float thickness = 0.25f;
            Vector3 halfWidth = Vector3.right * (settings.Width * 0.5f);

            // 同じ半径と軸を歩行経路でも使います。表面・裏面と側面を分けることで角の法線を保ちます。
            for (int strip = 0; strip < 4; strip++)
            {
                int first = vertices.Count;
                for (int i = 0; i <= settings.Segments; i++)
                {
                    float progress = (float)i / settings.Segments;
                    Quaternion frame = Quaternion.AngleAxis(progress * 90f, settings.Axis);
                    Vector3 up = frame * Vector3.up;
                    Vector3 point = settings.Center + frame * (settings.Entrance - settings.Center);
                    Vector3 left = point - halfWidth;
                    Vector3 right = point + halfWidth;
                    Vector3 backLeft = left - up * thickness;
                    Vector3 backRight = right - up * thickness;
                    (Vector3 a, Vector3 b, Vector3 normal) = strip switch
                    {
                        0 => (left, right, up),
                        1 => (backRight, backLeft, -up),
                        2 => (backLeft, left, Vector3.left),
                        _ => (right, backRight, Vector3.right)
                    };
                    vertices.Add(a);
                    vertices.Add(b);
                    normals.Add(normal);
                    normals.Add(normal);
                    uv.Add(new Vector2(0f, progress));
                    uv.Add(new Vector2(1f, progress));
                    if (i == 0)
                    {
                        continue;
                    }

                    int start = first + (i - 1) * 2;
                    triangles.Add(start);
                    triangles.Add(start + 2);
                    triangles.Add(start + 1);
                    triangles.Add(start + 1);
                    triangles.Add(start + 2);
                    triangles.Add(start + 3);
                }
            }

            var mesh = new Mesh { name = settings.Outer ? "Outer walkway" : "Inner walkway" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
