#if SN
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace AD3D_VehicleSolution.Runtime
{
    // Averages of a texture (or a part of it) read back from the GPU, for the diagnostics: the game's textures are not
    // readable from the CPU, so the region is blitted into a temporary RenderTexture (at most 1024 px a side, halving
    // so each step is a plain 2x2 average) and read from there. The same path is used for the game's textures and
    // ours, so their numbers compare. Values are 0..255; see Read's linear option for what colour space they are in.
    public static class TextureProbe
    {
        public struct Result
        {
            public bool ok;
            public string error;
            public int width, height;          // the size actually read
            public Color32 mean;               // every pixel
            public Color32 min, max;           // per channel, over every pixel (of the read, i.e. after the halving)
            public Color32 meanOpaque;         // pixels with alpha over half
            public float coverage;             // share of pixels with alpha over half
            public float saturation;           // mean (max - min channel) of those pixels, 0..1: about 0 = grey/white

            public override string ToString() =>
                !ok ? $"(not read: {error})"
                    : $"mean RGB {mean.r}/{mean.g}/{mean.b} alpha {mean.a} (of 255, {width}x{height} read)";

            public string Range() =>
                !ok ? $"(not read: {error})"
                    : $"mean R/G/B/A {mean.r}/{mean.g}/{mean.b}/{mean.a}, min {min.r}/{min.g}/{min.b}/{min.a}, max {max.r}/{max.g}/{max.b}/{max.a} (of 255, {width}x{height} read)";

            public string Sprite() =>
                !ok ? $"(not read: {error})"
                    : $"opaque part (alpha > 127) covers {coverage * 100f:0}%, its mean colour {meanOpaque.r}/{meanOpaque.g}/{meanOpaque.b} alpha {meanOpaque.a}, saturation {saturation:0.00}"
                      + (saturation < 0.08f && meanOpaque.r > 200 && meanOpaque.g > 200 && meanOpaque.b > 200 ? " -> white art (the game colours it)" : " -> coloured art");
        }

        // Whether the texture is stored as sRGB (sampled through a gamma-to-linear conversion in Linear colour space)
        public static string Srgb(Texture texture)
        {
            if (texture == null)
                return "-";
            try
            {
                var format = texture.graphicsFormat;
                return $"{format} ({(GraphicsFormatUtility.IsSRGBFormat(format) ? "sRGB" : "linear")})";
            }
            catch (System.Exception e)
            {
                return "? (" + e.GetType().Name + ")";
            }
        }

        // pixelRect: the part to read in the texture's own pixels (bottom-left origin); null = all of it.
        // linear: read into a linear RenderTexture, so the numbers are what a shader samples (in Linear colour space an
        // sRGB texture comes back converted to linear, a linear one as stored), whatever each texture's sRGB flag. The
        // default (false) gives an sRGB texture back as stored in the file and a linear one gamma-brightened. In Gamma
        // colour space nothing is converted either way.
        public static Result Read(Texture texture, Rect? pixelRect = null, bool linear = false)
        {
            var result = new Result();
            if (texture == null)
            {
                result.error = "no texture";
                return result;
            }
            if (!(texture is Texture2D) && !(texture is RenderTexture))
            {
                result.error = $"a {texture.GetType().Name}, not a 2D texture";
                return result;
            }
            var w = (float)texture.width;
            var h = (float)texture.height;
            var region = pixelRect ?? new Rect(0f, 0f, w, h);
            var tw = Mathf.Max(1, Mathf.RoundToInt(region.width));
            var th = Mathf.Max(1, Mathf.RoundToInt(region.height));
            while (tw > 1024 || th > 1024)
            {
                tw = Mathf.Max(1, tw / 2);
                th = Mathf.Max(1, th / 2);
            }

            var previous = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(tw, th, 0, RenderTextureFormat.ARGB32, linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.Default);
            Texture2D read = null;
            try
            {
                Graphics.Blit(texture, rt, new Vector2(region.width / w, region.height / h), new Vector2(region.x / w, region.y / h));
                RenderTexture.active = rt;
                read = new Texture2D(tw, th, TextureFormat.RGBA32, false);
                read.ReadPixels(new Rect(0f, 0f, tw, th), 0, 0, false);
                var pixels = read.GetPixels32();
                double r = 0, g = 0, b = 0, a = 0, or = 0, og = 0, ob = 0, oa = 0, sat = 0;
                var opaque = 0;
                byte r0 = 255, g0 = 255, b0 = 255, a0 = 255, r1 = 0, g1 = 0, b1 = 0, a1 = 0;
                foreach (var p in pixels)
                {
                    r += p.r; g += p.g; b += p.b; a += p.a;
                    if (p.r < r0) r0 = p.r; if (p.g < g0) g0 = p.g; if (p.b < b0) b0 = p.b; if (p.a < a0) a0 = p.a;
                    if (p.r > r1) r1 = p.r; if (p.g > g1) g1 = p.g; if (p.b > b1) b1 = p.b; if (p.a > a1) a1 = p.a;
                    if (p.a > 127)
                    {
                        opaque++;
                        or += p.r; og += p.g; ob += p.b; oa += p.a;
                        sat += (Mathf.Max(p.r, Mathf.Max(p.g, p.b)) - Mathf.Min(p.r, Mathf.Min(p.g, p.b))) / 255.0;
                    }
                }
                var n = Mathf.Max(1, pixels.Length);
                result.mean = new Color32((byte)(r / n), (byte)(g / n), (byte)(b / n), (byte)(a / n));
                result.min = new Color32(r0, g0, b0, a0);
                result.max = new Color32(r1, g1, b1, a1);
                if (opaque > 0)
                {
                    result.meanOpaque = new Color32((byte)(or / opaque), (byte)(og / opaque), (byte)(ob / opaque), (byte)(oa / opaque));
                    result.saturation = (float)(sat / opaque);
                }
                result.coverage = opaque / (float)n;
                result.width = tw;
                result.height = th;
                result.ok = true;
            }
            catch (System.Exception e)
            {
                result.error = e.GetType().Name + ": " + e.Message;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                if (read != null)
                    Object.DestroyImmediate(read);
            }
            return result;
        }

        // The whole texture's pixels as read back (at most 1024 a side, halving; bottom row first), for sampling at
        // given UVs. Null with error set when it cannot be read. linear: as in Read.
        public static Color32[] Pixels(Texture texture, bool linear, out int width, out int height, out string error)
        {
            width = height = 0;
            error = null;
            if (!(texture is Texture2D) && !(texture is RenderTexture))
            {
                error = texture == null ? "no texture" : $"a {texture.GetType().Name}, not a 2D texture";
                return null;
            }
            var tw = Mathf.Max(1, texture.width);
            var th = Mathf.Max(1, texture.height);
            while (tw > 1024 || th > 1024)
            {
                tw = Mathf.Max(1, tw / 2);
                th = Mathf.Max(1, th / 2);
            }
            var previous = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(tw, th, 0, RenderTextureFormat.ARGB32, linear ? RenderTextureReadWrite.Linear : RenderTextureReadWrite.Default);
            Texture2D read = null;
            try
            {
                Graphics.Blit(texture, rt);
                RenderTexture.active = rt;
                read = new Texture2D(tw, th, TextureFormat.RGBA32, false);
                read.ReadPixels(new Rect(0f, 0f, tw, th), 0, 0, false);
                width = tw;
                height = th;
                return read.GetPixels32();
            }
            catch (System.Exception e)
            {
                error = e.GetType().Name + ": " + e.Message;
                return null;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
                if (read != null)
                    Object.DestroyImmediate(read);
            }
        }

        // A sprite's own part of its (atlas) texture, from its UVs (textureRect throws for tightly packed sprites)
        public static Result Read(Sprite sprite)
        {
            if (sprite == null || sprite.texture == null)
                return new Result { error = "no sprite" };
            var uv = sprite.uv;
            if (uv == null || uv.Length == 0)
                return Read(sprite.texture);
            Vector2 min = uv[0], max = uv[0];
            foreach (var p in uv)
            {
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            var t = sprite.texture;
            return Read(t, new Rect(min.x * t.width, min.y * t.height, (max.x - min.x) * t.width, (max.y - min.y) * t.height));
        }
    }
}
#endif
