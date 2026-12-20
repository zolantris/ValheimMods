using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class LocateAssetInProject
{
    [MenuItem("CONTEXT/Object/Reveal in Unlocked Project Tab", false, 0)]
    [MenuItem("CONTEXT/Material/Reveal in Unlocked Project Tab", false, 0)]
    private static void ShowInProjectFolder(MenuCommand command)
    {
        Object target = command.context;
        Object assetToPing = GetUnderlyingAsset(target);

        if (assetToPing == null)
        {
            Debug.LogWarning($"[LocateAssetInProject] '{target.name}' is not a project asset.");
            return;
        }

        Type projectBrowserType = typeof(Editor).Assembly.GetType("UnityEditor.ProjectBrowser");
        Object[] allProjectWindows = Resources.FindObjectsOfTypeAll(projectBrowserType);

        if (allProjectWindows == null || allProjectWindows.Length == 0)
        {
            EditorWindow.GetWindow(projectBrowserType);
            allProjectWindows = Resources.FindObjectsOfTypeAll(projectBrowserType);
        }

        PropertyInfo isLockedProp = projectBrowserType.GetProperty("isLocked", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        EditorWindow targetWindow = null;

        // 1. Prefer an UNLOCKED Project tab
        foreach (Object obj in allProjectWindows)
        {
            EditorWindow win = obj as EditorWindow;
            if (win == null) continue;

            bool locked = isLockedProp != null && (bool)isLockedProp.GetValue(win);
            if (!locked)
            {
                targetWindow = win;
                if (EditorWindow.focusedWindow == win) break;
            }
        }

        // 2. Fallback: If ALL tabs are locked, grab the first one and temporarily unlock it
        bool wasLocked = false;
        if (targetWindow == null && allProjectWindows.Length > 0)
        {
            targetWindow = allProjectWindows[0] as EditorWindow;
            if (targetWindow != null && isLockedProp != null)
            {
                wasLocked = (bool)isLockedProp.GetValue(targetWindow);
                isLockedProp.SetValue(targetWindow, false);
            }
        }

        if (targetWindow == null) return;

        // 3. Clear any active search filter on that specific tab
        MethodInfo clearSearchMethod = projectBrowserType.GetMethod("ClearSearch", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        clearSearchMethod?.Invoke(targetWindow, null);

        // 4. Open the asset's folder directly in that specific tab WITHOUT changing Selection.activeObject
        int instanceId = assetToPing.GetInstanceID();
        MethodInfo frameObjectMethod = projectBrowserType.GetMethod("FrameObject", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        if (frameObjectMethod != null)
        {
            frameObjectMethod.Invoke(targetWindow, new object[] { instanceId, true });
        }
        else
        {
            string folderPath = Path.GetDirectoryName(AssetDatabase.GetAssetPath(assetToPing))?.Replace("\\", "/");
            Object folderObj = AssetDatabase.LoadAssetAtPath<Object>(folderPath);
            if (folderObj != null) EditorGUIUtility.PingObject(folderObj);
        }

        targetWindow.Repaint();

        // 5. Re-lock if we had to force-unlock it
        if (wasLocked && isLockedProp != null)
        {
            isLockedProp.SetValue(targetWindow, true);
        }
    }

    [MenuItem("CONTEXT/Object/Reveal in Unlocked Project Tab", true)]
    [MenuItem("CONTEXT/Material/Reveal in Unlocked Project Tab", true)]
    private static bool ValidateShowInProjectFolder(MenuCommand command)
    {
        return GetUnderlyingAsset(command.context) != null;
    }

    private static Object GetUnderlyingAsset(Object target)
    {
        if (target == null) return null;
        if (target is MonoBehaviour mb) return MonoScript.FromMonoBehaviour(mb);
        if (target is ScriptableObject so) return AssetDatabase.Contains(so) ? so : MonoScript.FromScriptableObject(so);
        if (AssetDatabase.Contains(target)) return target;
        return null;
    }
}
