using System.IO;
using UnityEditor;
using UnityEngine;

public static class CityBackdropMaker
{
    const string Dir = "Assets/Art/City";

    [MenuItem("Tools/ChainDrift/Tạo ảnh bìa thành phố mẫu")]
    public static void Make()
    {
        string png = Dir + "/CityBackdrop.png";
        if (File.Exists(png) &&
            !EditorUtility.DisplayDialog("Ghi đè ảnh bìa?", "Ảnh bìa đã tồn tại. Ghi đè sẽ mất ảnh bạn tự vẽ.", "Ghi đè", "Hủy"))
            return;

        Directory.CreateDirectory(Dir);
        Texture2D tex = Skyline();
        File.WriteAllBytes(png, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.Refresh();

        var imp = AssetImporter.GetAtPath(png) as TextureImporter;
        if (imp != null)
        {
            imp.textureType = TextureImporterType.Default;
            imp.filterMode = FilterMode.Point;
            imp.wrapModeU = TextureWrapMode.Repeat;
            imp.wrapModeV = TextureWrapMode.Clamp;
            imp.mipmapEnabled = false;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.alphaIsTransparency = true;
            imp.SaveAndReimport();
        }

        Shader sh = Shader.Find("ChainDrift/DriftToon");
        if (sh == null) { Debug.LogError("[City] Không tìm thấy shader ChainDrift/DriftToon."); return; }

        string matPath = Dir + "/Mat_CityBackdrop.mat";
        var t2 = AssetDatabase.LoadAssetAtPath<Texture2D>(png);
        var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        bool isNew = mat == null;
        if (isNew) mat = new Material(sh); else mat.shader = sh;
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", t2);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.66f, 0.72f, 0.82f, 1f));
        if (mat.HasProperty("_LitAmount")) mat.SetFloat("_LitAmount", 0f);
        if (mat.HasProperty("_DissolveAmount")) mat.SetFloat("_DissolveAmount", 0f);
        if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", 0.5f);
        if (isNew) AssetDatabase.CreateAsset(mat, matPath); else EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();
        Debug.Log("[City] Đã tạo ảnh bìa mẫu và vật liệu trong " + Dir + ".");
    }

    static Texture2D Skyline()
    {
        const int W = 512, H = 128;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
        var px = new Color32[W * H];                 // mặc định trong suốt
        var rnd = new System.Random(7);
        int x = 0;
        while (x < W)
        {
            int bw = Mathf.Min(W - x, rnd.Next(22, 58));
            if (W - x - bw < 16) bw = W - x;
            int bh = rnd.Next(52, 124);
            Color32 wall = (Color32)Color.Lerp(new Color(0.58f, 0.62f, 0.72f), new Color(0.78f, 0.80f, 0.88f), (float)rnd.NextDouble());
            Color32 win = (Color32)Color.Lerp(new Color(0.88f, 0.90f, 0.96f), new Color(1f, 0.93f, 0.62f), (float)rnd.NextDouble() * 0.5f);
            for (int xx = 0; xx < bw; xx++)
                for (int y = 0; y < bh; y++)
                {
                    bool window = (xx % 6 >= 2 && xx % 6 <= 3) && (y % 8 >= 3 && y % 8 <= 5)
                                  && xx > 1 && xx < bw - 2 && y > 4 && y < bh - 4;
                    px[y * W + x + xx] = window ? win : wall;
                }
            x += bw;
        }
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }
}