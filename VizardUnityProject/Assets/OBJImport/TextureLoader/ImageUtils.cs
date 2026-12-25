using UnityEngine;

namespace Dummiesman
{
    public static class ImageUtils
    {
        public static Texture2D ConvertToNormalMap(Texture2D tex)
        {
            // Standard reads tangent X from red times alpha. Keep RGB normals
            // linear and drop any unrelated alpha supplied by the image.
            var normal = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, true, true)
            {
                name = tex.name
            };
            normal.SetPixels32(tex.GetPixels32());
            normal.Apply();
            return normal;
        }
    }
}
