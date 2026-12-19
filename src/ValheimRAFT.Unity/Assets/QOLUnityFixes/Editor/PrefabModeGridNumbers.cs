using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class PrefabModeGridNumbers
{
    private const string PrefKey = "PrefabModeGridNumbers_Enabled";
    private const string MenuPath = "Tools/Prefab Mode Grid Numbers";
    private const float CellSize = 1f;
    private const float ProximityMargin = 2f;

    private static bool IsEnabled
    {
        get => EditorPrefs.GetBool(PrefKey, true);
        set => EditorPrefs.SetBool(PrefKey, value);
    }

    static PrefabModeGridNumbers()
    {
        SceneView.duringSceneGui += OnSceneGUI;
    }

    [MenuItem(MenuPath)]
    private static void ToggleFromMenu()
    {
        IsEnabled = !IsEnabled;
        SceneView.RepaintAll();
    }

    [MenuItem(MenuPath, true)]
    private static bool ToggleFromMenuValidate()
    {
        Menu.SetChecked(MenuPath, IsEnabled);
        return true;
    }

    private static void OnSceneGUI(SceneView sceneView)
    {
        PrefabStage prefabStage = PrefabStageUtility.GetCurrentPrefabStage();
        if (prefabStage == null || prefabStage.prefabContentsRoot == null) return;

        Vector3 forward = sceneView.camera.transform.forward;
        bool isXY = Mathf.Abs(Vector3.Dot(forward, Vector3.forward)) > 0.99f;
        bool isXZ = Mathf.Abs(Vector3.Dot(forward, Vector3.up)) > 0.99f;
        bool isZY = Mathf.Abs(Vector3.Dot(forward, Vector3.right)) > 0.99f;
        bool is2DView = isXY || isXZ || isZY;

        Handles.BeginGUI();

        if (IsEnabled && is2DView)
        {
            Vector2 p0 = HandleUtility.WorldToGUIPoint(Vector3.zero);
            Vector3 unitStep = isZY ? new Vector3(0f, 0f, CellSize) : new Vector3(CellSize, 0f, 0f);
            float pixelsPerCell = Vector2.Distance(p0, HandleUtility.WorldToGUIPoint(unitStep));

            if (pixelsPerCell >= 20f)
            {
                List<Bounds> objectBounds = CollectObjectBounds(prefabStage.prefabContentsRoot);

                if (objectBounds.Count > 0)
                {
                    Bounds total = objectBounds[0];
                    for (int i = 1; i < objectBounds.Count; i++)
                    {
                        total.Encapsulate(objectBounds[i]);
                    }

                    int minA, maxA, minB, maxB;
                    if (isXY)
                    {
                        minA = Mathf.FloorToInt((total.min.x - ProximityMargin) / CellSize);
                        maxA = Mathf.CeilToInt((total.max.x + ProximityMargin) / CellSize);
                        minB = Mathf.FloorToInt((total.min.y - ProximityMargin) / CellSize);
                        maxB = Mathf.CeilToInt((total.max.y + ProximityMargin) / CellSize);
                    }
                    else if (isXZ)
                    {
                        minA = Mathf.FloorToInt((total.min.x - ProximityMargin) / CellSize);
                        maxA = Mathf.CeilToInt((total.max.x + ProximityMargin) / CellSize);
                        minB = Mathf.FloorToInt((total.min.z - ProximityMargin) / CellSize);
                        maxB = Mathf.CeilToInt((total.max.z + ProximityMargin) / CellSize);
                    }
                    else
                    {
                        minA = Mathf.FloorToInt((total.min.z - ProximityMargin) / CellSize);
                        maxA = Mathf.CeilToInt((total.max.z + ProximityMargin) / CellSize);
                        minB = Mathf.FloorToInt((total.min.y - ProximityMargin) / CellSize);
                        maxB = Mathf.CeilToInt((total.max.y + ProximityMargin) / CellSize);
                    }

                    int scaledFontSize = Mathf.Clamp(Mathf.RoundToInt(pixelsPerCell * 0.24f), 6, 12);
                    float boxSize = pixelsPerCell * 0.95f;

                    GUIStyle coordStyle = new GUIStyle(EditorStyles.miniBoldLabel)
                    {
                        alignment = TextAnchor.MiddleCenter,
                        fontSize = scaledFontSize,
                        clipping = TextClipping.Overflow
                    };

                    for (int b = minB; b <= maxB; b++)
                    {
                        for (int a = minA; a <= maxA; a++)
                        {
                            float coordA = a * CellSize;
                            float coordB = b * CellSize;

                            if (!IsNearAnyObject(objectBounds, coordA, coordB, isXY, isXZ))
                                continue;

                            Vector3 worldPos;
                            if (isXY) worldPos = new Vector3(coordA, coordB, 0f);
                            else if (isXZ) worldPos = new Vector3(coordA, 0f, coordB);
                            else worldPos = new Vector3(0f, coordB, coordA);

                            Vector2 guiPoint = HandleUtility.WorldToGUIPoint(worldPos);
                            if (guiPoint.x < -boxSize || guiPoint.x > sceneView.position.width + boxSize ||
                                guiPoint.y < -boxSize || guiPoint.y > sceneView.position.height + boxSize)
                            {
                                continue;
                            }

                            if (a == 0 && b == 0)
                                coordStyle.normal.textColor = Color.yellow;
                            else if (a == 0 || b == 0)
                                coordStyle.normal.textColor = new Color(1f, 1f, 1f, 0.7f);
                            else
                                coordStyle.normal.textColor = new Color(1f, 1f, 1f, 0.45f);

                            Rect rect = new Rect(
                                guiPoint.x - (boxSize * 0.5f),
                                guiPoint.y - (boxSize * 0.5f),
                                boxSize,
                                boxSize
                            );
                            GUI.Label(rect, $"{a},{b}", coordStyle);
                        }
                    }
                }
            }
        }

        DrawOverlayControls(sceneView, is2DView);

        Handles.EndGUI();
    }

    private static List<Bounds> CollectObjectBounds(GameObject root)
    {
        List<Bounds> list = new List<Bounds>();

        foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            list.Add(TransformBounds(mf.transform.localToWorldMatrix, mf.sharedMesh.bounds));
        }

        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r.GetComponent<MeshFilter>() != null) continue;
            if (r.bounds.size != Vector3.zero)
            {
                list.Add(r.bounds);
            }
        }

        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t == root.transform) continue;
            list.Add(new Bounds(t.position, Vector3.zero));
        }

        return list;
    }

    private static bool IsNearAnyObject(List<Bounds> boundsList, float a, float b, bool isXY, bool isXZ)
    {
        for (int i = 0; i < boundsList.Count; i++)
        {
            Bounds bd = boundsList[i];
            float minA, maxA, minB, maxB;

            if (isXY)
            {
                minA = bd.min.x; maxA = bd.max.x;
                minB = bd.min.y; maxB = bd.max.y;
            }
            else if (isXZ)
            {
                minA = bd.min.x; maxA = bd.max.x;
                minB = bd.min.z; maxB = bd.max.z;
            }
            else
            {
                minA = bd.min.z; maxA = bd.max.z;
                minB = bd.min.y; maxB = bd.max.y;
            }

            if (a >= minA - ProximityMargin && a <= maxA + ProximityMargin &&
                b >= minB - ProximityMargin && b <= maxB + ProximityMargin)
            {
                return true;
            }
        }
        return false;
    }

    private static Bounds TransformBounds(Matrix4x4 matrix, Bounds localBounds)
    {
        Vector3 center = matrix.MultiplyPoint3x4(localBounds.center);
        Vector3 extents = localBounds.extents;

        Vector3 axisX = matrix.MultiplyVector(new Vector3(extents.x, 0f, 0f));
        Vector3 axisY = matrix.MultiplyVector(new Vector3(0f, extents.y, 0f));
        Vector3 axisZ = matrix.MultiplyVector(new Vector3(0f, 0f, extents.z));

        extents.x = Mathf.Abs(axisX.x) + Mathf.Abs(axisY.x) + Mathf.Abs(axisZ.x);
        extents.y = Mathf.Abs(axisX.y) + Mathf.Abs(axisY.y) + Mathf.Abs(axisZ.y);
        extents.z = Mathf.Abs(axisX.z) + Mathf.Abs(axisY.z) + Mathf.Abs(axisZ.z);

        return new Bounds(center, extents * 2f);
    }

    private static void DrawOverlayControls(SceneView sceneView, bool is2DView)
    {
        float panelWidth = 235f;
        float panelHeight = 46f;
        float margin = 10f;

        Rect panelRect = new Rect(
            margin,
            sceneView.position.height - panelHeight - margin - 22f,
            panelWidth,
            panelHeight
        );

        GUILayout.BeginArea(panelRect, EditorStyles.helpBox);

        bool newState = GUILayout.Toggle(IsEnabled, " Show Grid Coords", EditorStyles.miniButton);
        if (newState != IsEnabled)
        {
            IsEnabled = newState;
            sceneView.Repaint();
        }

        string statusNote = !IsEnabled
            ? "Hidden (PrefabModeGridNumbers.cs)"
            : is2DView
                ? "Overlay: PrefabModeGridNumbers.cs"
                : "2D view only (PrefabModeGridNumbers.cs)";

        GUIStyle noteStyle = new GUIStyle(EditorStyles.miniLabel)
        {
            fontSize = 9,
            normal = { textColor = new Color(0.75f, 0.75f, 0.75f, 1f) }
        };
        GUILayout.Label(statusNote, noteStyle);

        GUILayout.EndArea();
    }
}
