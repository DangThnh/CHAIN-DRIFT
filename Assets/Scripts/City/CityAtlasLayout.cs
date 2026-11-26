using UnityEngine;

// Bố cục atlas dùng chung cho công cụ sinh tòa nhà và công cụ tạo asset (Editor).
// Mặt tiền: các kiểu xếp NGANG, mỗi ô là MỘT tầng x MỘT nhịp cửa sổ (32x48 px, tỉ lệ 2:3 khớp bayWidth 2m x floorHeight 3m).
// Số kiểu = chiều rộng ảnh / 32 (công cụ sinh nhà tự đọc), nên bạn có thể vẽ lại atlas với bao nhiêu kiểu cũng được.
// Dải màu: 1 pixel = 1 màu. 8 màu đầu có ý nghĩa cố định, từ màu thứ 9 trở đi là màu nhấn (mái hiên, bảng hiệu).
public static class CityAtlasLayout
{
    public const int BaseStyles = 12;        // số kiểu màu gốc
    public const int GeneratedStyles = 24;   // 12 kiểu mới + 12 kiểu cũ (ố, vệt mưa)
    public const int TileW = 32;
    public const int TileH = 48;
    public const int GeneratedPalette = 16;

    public const int Terracotta = 0, Slate = 1, Concrete = 2, Teal = 3,
                     SignPink = 4, SignYellow = 5, SignCyan = 6, OffWhite = 7;
    public const int NamedColors = 8;

    public static readonly Color[] Walls =
    {
        new Color(0.94f, 0.88f, 0.62f), new Color(0.96f, 0.76f, 0.66f), new Color(0.82f, 0.52f, 0.46f),
        new Color(0.72f, 0.88f, 0.80f), new Color(0.80f, 0.80f, 0.78f), new Color(0.95f, 0.92f, 0.85f),
        new Color(0.86f, 0.78f, 0.60f), new Color(0.70f, 0.80f, 0.90f), new Color(0.90f, 0.70f, 0.72f),
        new Color(0.62f, 0.72f, 0.58f), new Color(0.88f, 0.84f, 0.76f), new Color(0.76f, 0.68f, 0.64f)
    };

    public static readonly Color[] Trims =
    {
        new Color(0.78f, 0.22f, 0.20f), new Color(0.20f, 0.45f, 0.36f), new Color(0.95f, 0.95f, 0.92f),
        new Color(0.25f, 0.28f, 0.32f), new Color(0.78f, 0.22f, 0.20f), new Color(0.95f, 0.95f, 0.92f),
        new Color(0.20f, 0.45f, 0.36f), new Color(0.25f, 0.28f, 0.32f), new Color(0.95f, 0.95f, 0.92f),
        new Color(0.78f, 0.22f, 0.20f), new Color(0.25f, 0.28f, 0.32f), new Color(0.20f, 0.45f, 0.36f)
    };

    public static readonly Color[] Palette =
    {
        new Color(0.76f, 0.42f, 0.30f), new Color(0.38f, 0.40f, 0.45f), new Color(0.72f, 0.72f, 0.70f),
        new Color(0.30f, 0.58f, 0.55f), new Color(0.96f, 0.30f, 0.58f), new Color(0.98f, 0.82f, 0.22f),
        new Color(0.25f, 0.75f, 0.95f), new Color(0.95f, 0.93f, 0.88f),
        // màu nhấn thêm (mái hiên, bảng hiệu)
        new Color(0.85f, 0.25f, 0.22f), new Color(0.35f, 0.72f, 0.35f), new Color(0.98f, 0.60f, 0.20f),
        new Color(0.62f, 0.40f, 0.85f), new Color(0.72f, 0.90f, 0.30f), new Color(0.22f, 0.30f, 0.55f),
        new Color(0.55f, 0.38f, 0.28f), new Color(0.60f, 0.82f, 0.98f)
    };

    static readonly Color Glass = new Color(0.45f, 0.62f, 0.75f);

    // Khoảng U của một kiểu (thụt 1 texel mỗi bên để không lẫn ô kề bên)
    public static void StyleU(int style, int styleCount, out float u0, out float u1)
    {
        float aw = Mathf.Max(1, styleCount) * TileW;
        u0 = (style * TileW + 1f) / aw;
        u1 = ((style + 1) * TileW - 1f) / aw;
    }

    public static Vector2 PaletteUV(int index, int count)
    {
        return new Vector2((index + 0.5f) / Mathf.Max(1, count), 0.5f);
    }

    public static Texture2D BuildFacadeAtlas()
    {
        int aw = GeneratedStyles * TileW;
        var tex = new Texture2D(aw, TileH, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Repeat;
        var px = new Color32[aw * TileH];

        for (int s = 0; s < GeneratedStyles; s++)
        {
            int b = s % BaseStyles;
            bool worn = s >= BaseStyles;
            Color wall = Walls[b] * (worn ? 0.86f : 1f);
            Color trim = Trims[worn ? (b + 5) % BaseStyles : b];
            Color slab = wall * 0.82f;
            Color glassA = Glass * (worn ? 0.70f : 0.80f);
            Color glassB = Glass * (worn ? 0.95f : 1.10f);

            for (int y = 0; y < TileH; y++)
                for (int x = 0; x < TileW; x++)
                {
                    Color c = wall;
                    if (y < 4) c = slab;                                              // sàn ban công
                    if (worn && y >= 44) c = wall * 0.85f;                            // vệt bẩn dưới sàn tầng trên
                    if (worn && (x == 8 || x == 23) && y >= 4 && y <= 13) c = wall * 0.80f;   // vệt mưa
                    if (y >= 11 && y <= 12 && x >= 5 && x <= 26) c = slab;            // bệ cửa sổ
                    if (x >= 6 && x <= 25 && y >= 14 && y <= 39)                      // cửa sổ
                    {
                        bool frame = x < 8 || x > 23 || y < 16 || y > 37;
                        bool mull = x == 15 || x == 16 || y == 26 || y == 27;
                        if (frame || mull) c = trim;
                        else c = Color.Lerp(glassA, glassB, (y - 16) / 21f);
                    }
                    c.a = 1f;
                    px[y * aw + s * TileW + x] = c;
                }
        }
        tex.SetPixels32(px);
        tex.Apply(false, false);   // vẫn đọc được để Editor lưu ra PNG
        return tex;
    }

    public static Texture2D BuildPaletteStrip()
    {
        var tex = new Texture2D(GeneratedPalette, 1, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Point;
        tex.wrapMode = TextureWrapMode.Clamp;
        var px = new Color32[GeneratedPalette];
        for (int i = 0; i < GeneratedPalette; i++) { Color c = Palette[i]; c.a = 1f; px[i] = c; }
        tex.SetPixels32(px);
        tex.Apply(false, false);
        return tex;
    }
}