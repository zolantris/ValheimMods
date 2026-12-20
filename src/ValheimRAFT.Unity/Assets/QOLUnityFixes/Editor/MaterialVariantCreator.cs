using System.IO;
using UnityEditor;
using UnityEngine;

public static class MaterialVariantCreator
{
    // 1. Right-click a Material in the PROJECT WINDOW (top-level menu, no digging into "Create")
    [MenuItem("Assets/Create Material Variant (In Same Folder)", false, 20)]
    private static void CreateVariantFromProject()
    {
        CreateVariantFor(Selection.activeObject as Material);
    }

    [MenuItem("Assets/Create Material Variant (In Same Folder)", true)]
    private static bool ValidateCreateVariantFromProject()
    {
        return Selection.activeObject is Material;
    }

    // 2. Right-click a Material header in the INSPECTOR
    [MenuItem("CONTEXT/Material/Create Material Variant (In Same Folder)", false, 1)]
    private static void CreateVariantFromInspector(MenuCommand command)
    {
        CreateVariantFor(command.context as Material);
    }

    [MenuItem("CONTEXT/Material/Create Material Variant (In Same Folder)", true)]
    private static bool ValidateCreateVariantFromInspector(MenuCommand command)
    {
        return command.context is Material;
    }

    private static void CreateVariantFor(Material parentMat)
    {
        if (parentMat == null) return;

        string assetPath = AssetDatabase.GetAssetPath(parentMat);
        string folderPath = Path.GetDirectoryName(assetPath);
        string baseName = parentMat.name;

        // Find the lowest available number starting at 1
        int index = 1;
        string targetPath;
        do
        {
            targetPath = Path.Combine(folderPath, $"{baseName}_{index}.mat");
            index++;
        }
        while (File.Exists(targetPath));

        // Create and link the Material Variant
        Material variant = new Material(parentMat);
        variant.parent = parentMat;

        AssetDatabase.CreateAsset(variant, targetPath);
        AssetDatabase.SaveAssets();

        // Highlight the newly created variant in the Project window
        EditorUtility.FocusProjectWindow();
        Selection.activeObject = variant;
    }
}
