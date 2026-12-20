using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
public static class SmartProjectCopyPaste
{
    private static string[] copiedAssetPaths = Array.Empty<string>();
    private static readonly MethodInfo getActiveFolderPathMethod;

    static SmartProjectCopyPaste()
    {
        // Hook into Project Window GUI events
        EditorApplication.projectWindowItemOnGUI += OnProjectWindowItemGUI;

        // Cache internal Unity method to get the currently open folder in the Project window
        Type projectWindowUtilType = typeof(ProjectWindowUtil);
        getActiveFolderPathMethod = projectWindowUtilType.GetMethod(
            "GetActiveFolderPath",
            BindingFlags.Static | BindingFlags.NonPublic
        );
    }

    private static void OnProjectWindowItemGUI(string guid, Rect selectionRect)
    {
        Event e = Event.current;
        if (e == null || e.type != EventType.KeyDown) return;

        bool isModifierPressed = e.control || e.command;
        if (!isModifierPressed) return;

        // COPY (Ctrl+C / Cmd+C)
        if (e.keyCode == KeyCode.C)
        {
            if (Selection.assetGUIDs.Length > 0)
            {
                copiedAssetPaths = Array.ConvertAll(Selection.assetGUIDs, AssetDatabase.GUIDToAssetPath);
                // Do not call e.Use() here so standard clipboard behavior still works if needed
            }
        }
        // PASTE (Ctrl+V / Cmd+V)
        else if (e.keyCode == KeyCode.V && copiedAssetPaths.Length > 0)
        {
            e.Use(); // Consume the event to override Unity's default paste
            PasteAssets();
        }
    }

    private static void PasteAssets()
    {
        string activeFolder = GetActiveProjectFolder();
        bool isSearching = IsProjectWindowSearching();

        foreach (string sourcePath in copiedAssetPaths)
        {
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath)) continue;

            // If searching (or if active folder can't be determined), paste into the original source folder.
            // Otherwise, paste into the currently open folder.
            string targetFolder = (isSearching || string.IsNullOrEmpty(activeFolder))
                ? Path.GetDirectoryName(sourcePath)
                : activeFolder;

            string fileName = Path.GetFileNameWithoutExtension(sourcePath);
            string extension = Path.GetExtension(sourcePath);

            // Generate <NAME>_<lowest_number>
            int index = 1;
            string targetPath;
            do
            {
                targetPath = Path.Combine(targetFolder, $"{fileName}_{index}{extension}").Replace("\\", "/");
                index++;
            }
            while (File.Exists(targetPath));

            AssetDatabase.CopyAsset(sourcePath, targetPath);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    private static string GetActiveProjectFolder()
    {
        if (getActiveFolderPathMethod != null)
        {
            return getActiveFolderPathMethod.Invoke(null, null) as string;
        }
        return "Assets";
    }

    private static bool IsProjectWindowSearching()
    {
        // Check the currently focused window (ProjectBrowser) for an active search filter via reflection
        EditorWindow focusedWindow = EditorWindow.focusedWindow;
        if (focusedWindow != null && focusedWindow.GetType().Name == "ProjectBrowser")
        {
            FieldInfo searchFilterField = focusedWindow.GetType().GetField(
                "m_SearchFilter",
                BindingFlags.Instance | BindingFlags.NonPublic
            );

            if (searchFilterField != null)
            {
                object searchFilter = searchFilterField.GetValue(focusedWindow);
                if (searchFilter != null)
                {
                    MethodInfo isSearchingMethod = searchFilter.GetType().GetMethod("IsSearching");
                    if (isSearchingMethod != null)
                    {
                        return (bool)isSearchingMethod.Invoke(searchFilter, null);
                    }
                }
            }
        }
        return false;
    }
}
