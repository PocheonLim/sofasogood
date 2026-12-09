using System.IO;
using UnityEditor;
using UnityEngine;

namespace SofaSoGood.Editor
{
    /// <summary>Localization/Source/{locale}.json이 바뀌면 String Table에 자동으로 동기화한다.</summary>
    public sealed class LocalizationSourcePostprocessor : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            bool any = false;
            foreach (var path in imported)
            {
                if (!path.StartsWith(LocalizationSetup.SourceDir + "/") || !path.EndsWith(".json")) continue;
                string code = Path.GetFileNameWithoutExtension(path);
                LocalizationSetup.SyncLocale(code);
                Debug.Log($"[Localization] 동기화: {path}");
                any = true;
            }
            if (any) AssetDatabase.SaveAssets();
        }
    }
}
