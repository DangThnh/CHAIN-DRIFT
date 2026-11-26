using System.IO;
using UnityEditor;
using UnityEngine;

public static class CityAssetMaker
{
    const string Dir = "Assets/Art/City";

    [MenuItem("Tools/ChainDrift/Tạo atlas và vật liệu thành phố")]
    public static void Make()
    {
        string facadePng = Dir + "/CityFacadeAtlas.png";
        string palettePng = Dir + "/CityPalette.png";
        if ((File.Exists(facadePng) || File.Exists(palettePng)) &&
            !EditorUtility.DisplayDialog("Ghi đè atlas?",
                "Atlas đã tồn tại. Ghi đè sẽ mất những chỉnh sửa tay của bạn (nếu có).", "Ghi đè", "Hủy"))
            return;

        Directory.CreateDirectory(Dir);
        Save(CityAtlasLayout.BuildFacadeAtlas(), facadePng);
        Save(CityAtlasLayout.BuildPaletteStrip(), palettePng);
        AssetDatabase.Refresh();

        Setup(facadePng, TextureWrapMode.Repeat);
        Setup(palettePng, TextureWrapMode.Clamp);
        MakeMaterial(Dir + "/Mat_CityFacade.mat", facadePng);
        MakeMaterial(Dir + "/Mat_CityPalette.mat", palettePng);
        AssetDatabase.SaveAssets();
        Debug.Log("[City] Đã tạo atlas và vật liệu trong " + Dir + ".");
    }

    static void Save(Texture2D tex, string path)
    {
        File.WriteAllBytes(path, tex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(tex);
    }

    static void Setup(string path, TextureWrapMode wrap)
    {
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp == null) return;
        imp.textureType = TextureImporterType.Default;
        imp.filterMode = FilterMode.Point;
        imp.wrapMode = wrap;
        imp.mipmapEnabled = false;
        imp.npotScale = TextureImporterNPOTScale.None;
        imp.textureCompression = TextureImporterCompression.Uncompressed;
        imp.alphaIsTransparency = false;
        imp.SaveAndReimport();
    }

    static void MakeMaterial(string path, string texPath)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Simple Lit");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) { Debug.LogError("[City] Không tìm thấy shader URP."); return; }

        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool isNew = mat == null;
        if (isNew) mat = new Material(sh); else mat.shader = sh;

        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex); else mat.mainTexture = tex;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        if (mat.HasProperty("_SpecColor")) mat.SetColor("_SpecColor", Color.black);
        mat.enableInstancing = true;

        if (isNew) AssetDatabase.CreateAsset(mat, path); else EditorUtility.SetDirty(mat);
    }
}