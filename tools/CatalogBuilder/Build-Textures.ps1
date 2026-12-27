<#
  내려받은 원본 지도에서 src\ui\textures의 배포용 파일을 만든다. 출처, 주소, 라이선스, 가공 내용은 docs\ASSETS_ATTRIBUTION.md에 있다.
  사용법: .\tools\CatalogBuilder\Build-Textures.ps1 <원본 폴더>

  원본 폴더에 필요한 파일:
    sss_<이름>.jpg, sss_saturn_ring_alpha.png   Solar System Scope 2K (CC BY 4.0)
    nasa_moon.jpg                               NASA SVS CGI Moon Kit lroc_color_2k.jpg
    usgs_<이름>.jpg                              USGS Astrogeology WMS, EPSG:4326 -180..180, 2048x1024
#>
param([Parameter(Mandatory)][string]$Source)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot\..\..").Path
$out = Join-Path $repo 'src\ui\textures'
New-Item -ItemType Directory -Force $out | Out-Null
Add-Type -AssemblyName System.Drawing

Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public static class TextureTool
{
    static byte[] Pixels(Bitmap b)
    {
        BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        byte[] p = new byte[b.Width * b.Height * 4];
        Marshal.Copy(d.Scan0, p, 0, p.Length);
        b.UnlockBits(d);
        return p;
    }

    static Bitmap FromPixels(byte[] p, int w, int h)
    {
        Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        BitmapData d = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        Marshal.Copy(p, 0, d.Scan0, p.Length);
        b.UnlockBits(d);
        return b;
    }

    public static Bitmap Resize(string path, int w, int h)
    {
        using (Image source = Image.FromFile(path))
        {
            Bitmap b = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            using (ImageAttributes wrap = new ImageAttributes())
            {
                wrap.SetWrapMode(WrapMode.TileFlipXY); // 가장자리가 어두워지지 않게
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(source, new Rectangle(0, 0, w, h), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, wrap);
            }
            return b;
        }
    }

    // 극 쪽의 자료 없는 영역(흰색 또는 검은색)을 경계의 밝기에서 전체 평균으로 이어 채운다.
    public static Bitmap FillUnmapped(Bitmap b, bool white)
    {
        int w = b.Width, h = b.Height, margin = 5;
        byte[] p = Pixels(b);
        Func<int, int, bool> empty = delegate(int x, int y)
        {
            int i = (y * w + x) * 4;
            return white ? p[i] > 243 && p[i + 1] > 243 && p[i + 2] > 243 : p[i] < 9 && p[i + 1] < 9 && p[i + 2] < 9;
        };
        int[] top = new int[w], bottom = new int[w];
        for (int x = 0; x < w; x++)
        {
            int y = 0;
            while (y < h / 2 && empty(x, y)) y++;
            top[x] = y == 0 ? 0 : y + margin;
            y = h - 1;
            while (y > h / 3 && empty(x, y)) y--;
            bottom[x] = y == h - 1 ? h : y - margin + 1;
            if (white) continue;
            // 검은 틈은 극에 닿지 않고 떨어져 있기도 하다. 고위도에서 처음 나오는 틈부터 채운다.
            for (y = (int)(h * 0.84); y < bottom[x] - 2; y++)
                if (empty(x, y) && empty(x, y + 1) && empty(x, y + 2)) bottom[x] = y - margin;
        }
        double[] mean = new double[3];
        long n = 0;
        for (int x = 0; x < w; x++)
            for (int y = top[x]; y < bottom[x]; y++, n++)
                for (int c = 0; c < 3; c++) mean[c] += p[(y * w + x) * 4 + c];
        for (int c = 0; c < 3; c++) mean[c] /= n;

        double[][] edges = { EdgeColors(p, w, h, top, true, 28), EdgeColors(p, w, h, bottom, false, 28) };
        Random random = new Random(7);
        for (int x = 0; x < w; x++)
            for (int y = 0; y < h; y++)
            {
                bool above = y < top[x], below = y >= bottom[x];
                if (!above && !below) continue;
                double d = above ? top[x] - y : y - bottom[x] + 1, t = Math.Min(1, d / (h * 0.16));
                t = t * t * (3 - 2 * t);
                double grain = (random.NextDouble() - 0.5) * 5;
                for (int c = 0; c < 3; c++)
                    p[(y * w + x) * 4 + c] = Clamp(edges[above ? 0 : 1][x * 3 + c] * (1 - t) + mean[c] * t + grain);
            }
        return FromPixels(p, w, h);
    }

    static double[] EdgeColors(byte[] p, int w, int h, int[] edge, bool top, int spread)
    {
        double[] raw = new double[w * 3], smooth = new double[w * 3];
        for (int x = 0; x < w; x++)
            for (int c = 0; c < 3; c++)
            {
                double sum = 0;
                for (int k = 0; k < 8; k++)
                    sum += p[(Math.Min(h - 1, Math.Max(0, top ? edge[x] + k : edge[x] - 1 - k)) * w + x) * 4 + c];
                raw[x * 3 + c] = sum / 8;
            }
        for (int x = 0; x < w; x++)
            for (int c = 0; c < 3; c++)
            {
                double sum = 0;
                for (int k = -spread; k <= spread; k++) sum += raw[((x + k + w) % w) * 3 + c];
                smooth[x * 3 + c] = sum / (2 * spread + 1);
            }
        return smooth;
    }

    // 흑백 지도에 카탈로그 색을 입힌다. 평균 밝기는 mean으로 맞춘다.
    public static Bitmap Tint(Bitmap b, Color tint, double mean)
    {
        byte[] p = Pixels(b);
        double sum = 0, light = (tint.R * 0.299 + tint.G * 0.587 + tint.B * 0.114) / 255;
        for (int i = 0; i < p.Length; i += 4) sum += p[i] * 0.114 + p[i + 1] * 0.587 + p[i + 2] * 0.299;
        double gain = mean * 255 / (sum / (p.Length / 4));
        double[] color = { tint.B / 255.0 / light, tint.G / 255.0 / light, tint.R / 255.0 / light };
        for (int i = 0; i < p.Length; i += 4)
        {
            double y = (p[i] * 0.114 + p[i + 1] * 0.587 + p[i + 2] * 0.299) * gain;
            for (int c = 0; c < 3; c++) p[i + c] = Clamp(y * color[c]);
        }
        return FromPixels(p, b.Width, b.Height);
    }

    static byte Clamp(double v) { return (byte)Math.Max(0, Math.Min(255, Math.Round(v))); }

    public static void SaveJpeg(Bitmap b, string path, long quality)
    {
        using (Bitmap opaque = b.Clone(new Rectangle(0, 0, b.Width, b.Height), PixelFormat.Format24bppRgb))
        using (EncoderParameters options = new EncoderParameters(1))
        {
            options.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
            foreach (ImageCodecInfo codec in ImageCodecInfo.GetImageEncoders())
                if (codec.MimeType == "image/jpeg") opaque.Save(path, codec, options);
        }
    }
}
'@

$colors = @{}
$catalog = [IO.File]::ReadAllText("$repo\catalog\core.catalog.json", [Text.Encoding]::UTF8) | ConvertFrom-Json
foreach ($b in $catalog.bodies) { $colors[$b.id] = $b.display.color }

# 이름, 원본, 가로 크기, 채울 빈 영역(없음/white/black), 착색할 때의 평균 밝기(0이면 원래 색)
$maps = @(
  , @('sun', 'sss_sun.jpg', 1024, '', 0)
  , @('mercury', 'sss_mercury.jpg', 1024, '', 0)
  , @('venus', 'sss_venus_atmosphere.jpg', 1024, '', 0)
  , @('earth', 'sss_earth_daymap.jpg', 2048, '', 0)
  , @('earth_night', 'sss_earth_nightmap.jpg', 1024, '', 0)
  , @('earth_clouds', 'sss_earth_clouds.jpg', 1024, '', 0)
  , @('mars', 'sss_mars.jpg', 2048, '', 0)
  , @('jupiter', 'sss_jupiter.jpg', 2048, '', 0)
  , @('saturn', 'sss_saturn.jpg', 1024, '', 0)
  , @('uranus', 'sss_uranus.jpg', 1024, '', 0)
  , @('neptune', 'sss_neptune.jpg', 1024, '', 0)
  , @('moon', 'nasa_moon.jpg', 1024, '', 0)
  , @('io', 'usgs_io.jpg', 1024, '', 0)
  , @('europa', 'usgs_europa.jpg', 1024, 'black', 0.66)
  , @('ganymede', 'usgs_ganymede.jpg', 1024, 'black', 0.46)
  , @('callisto', 'usgs_callisto.jpg', 1024, 'black', 0.36)
  , @('triton', 'usgs_triton.jpg', 1024, 'white', 0.6)
  , @('pluto', 'usgs_pluto.jpg', 1024, 'white', 0.55)
  , @('charon', 'usgs_charon.jpg', 1024, 'white', 0.46)
)
foreach ($map in $maps) {
  $name, $file, $width, $gap, $mean = $map
  $image = [TextureTool]::Resize((Join-Path $Source $file), $width, $width / 2)
  if ($gap) { $image = [TextureTool]::FillUnmapped($image, $gap -eq 'white') }
  if ($mean -gt 0) { $image = [TextureTool]::Tint($image, [Drawing.ColorTranslator]::FromHtml($colors[$name]), $mean) }
  [TextureTool]::SaveJpeg($image, "$out\$name.jpg", 86)
  $image.Dispose()
}

# 고리는 반지름 방향으로만 변하므로 한 줄이면 된다.
$strip = [TextureTool]::Resize((Join-Path $Source 'sss_saturn_ring_alpha.png'), 1024, 1)
$strip.Save("$out\saturn_ring.png", [Drawing.Imaging.ImageFormat]::Png)
$strip.Dispose()

$total = 0
Get-ChildItem $out | Where-Object { $_.Extension -in '.jpg', '.png' } | Sort-Object Name | ForEach-Object {
  $image = [Drawing.Image]::FromFile($_.FullName)
  '{0,-18} {1,5}x{2,-5} {3,8:N0} B  sha256 {4}' -f $_.Name, $image.Width, $image.Height, $_.Length, (Get-FileHash $_.FullName -Algorithm SHA256).Hash.Substring(0, 16).ToLower()
  $image.Dispose()
  $total += $_.Length
}
'합계 {0:N0} B ({1:N2} MB)' -f $total, ($total / 1MB)
