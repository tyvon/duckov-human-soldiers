using System.IO;
using UnityEditor;
using UnityEngine;

// Сборка AssetBundle "soldier" (префаб CharacterSoldier).
// Из редактора: Tools/Duckov/Build Bundles (macOS).
// Из терминала: scripts/build-bundle.sh (--windows для Windows)
public static class BuildSoldierBundles
{
    [MenuItem("Tools/Duckov/Build Bundles (macOS)")]
    public static void BuildMac() =>
        Build(BuildTarget.StandaloneOSX, "Build/AssetBundles/StandaloneOSX");

    [MenuItem("Tools/Duckov/Build Bundles (Windows)")]
    public static void BuildWin() =>
        Build(BuildTarget.StandaloneWindows64, "Build/AssetBundles/StandaloneWindows64");

    static void Build(BuildTarget target, string dir)
    {
        Directory.CreateDirectory(dir);
        var manifest = BuildPipeline.BuildAssetBundles(
            dir,
            BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode,
            target);
        if (manifest == null)
        {
            Debug.LogError($"Сборка бандлов для {target} не удалась");
            if (Application.isBatchMode) EditorApplication.Exit(1);
            return;
        }
        foreach (var name in manifest.GetAllAssetBundles())
            Debug.Log($"Собран {name} для {target} в {dir}");
    }
}
