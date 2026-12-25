/*
 * Copyright (c) 2019 Dummiesman
 *
 * Permission is hereby granted, free of charge, to any person obtaining a copy
 * of this software and associated documentation files (the "Software"), to deal
 * in the Software without restriction, including without limitation the rights
 * to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
 * copies of the Software, and to permit persons to whom the Software is
 * furnished to do so, subject to the following conditions:
 *
 * The above copyright notice and this permission notice shall be included in
 * all copies or substantial portions of the Software.
*/

using Dummiesman;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

public class MTLLoader
{
    public List<string> SearchPaths = new List<string> { string.Empty, "%FileName%_Textures" };

    private FileInfo file;
    private readonly HashSet<Texture2D> temporary = new HashSet<Texture2D>();
    private const string EmissionTag = "VizardAuthoredEmission";

    internal static bool HasAuthoredEmission(Material material) =>
        string.Equals(material.GetTag(EmissionTag, false), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Override to resolve textures for stream-based imports.</summary>
    public virtual Texture2D TextureLoadFunction(string path, bool isNormalMap)
    {
        foreach (string search in SearchPaths)
        {
            string directory = file == null ? search : Path.Combine(file.DirectoryName,
                search.Replace("%FileName%", Path.GetFileNameWithoutExtension(file.Name)));
            string fullPath = Path.Combine(directory, path);
            if (!File.Exists(fullPath)) continue;
            var texture = ImageLoader.LoadTexture(fullPath);
            if (!texture) return null;
            temporary.Add(texture);
            if (!isNormalMap) return texture;
            var normal = ImageUtils.ConvertToNormalMap(texture);
            temporary.Add(normal);
            return normal;
        }
        return null;
    }

    public Dictionary<string, Material> Load(string path)
    {
        using var stream = File.OpenRead(path);
        file = new FileInfo(path);
        try { return Load(stream); }
        finally { file = null; }
    }

    /// <summary>Resolve each complete material so declaration order cannot change its workflow.</summary>
    public Dictionary<string, Material> Load(Stream input)
    {
        var materials = new Dictionary<string, Material>();
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string name = null;
        void Finish()
        {
            if (name == null) return;
            try
            {
                materials[name] = CreateMaterial(name, fields);
            }
            finally
            {
                // Only release source images loaded here and replaced by packed maps.
                foreach (var source in temporary) UnityEngine.Object.Destroy(source);
                temporary.Clear();
                fields.Clear();
            }
        }

        using var reader = new StreamReader(input, Encoding.UTF8, true, 1024, true);
        string line;
        while ((line = reader.ReadLine()) != null)
        {
            line = line.Clean();
            int comment = line.IndexOf(" #", StringComparison.Ordinal);
            if (comment >= 0 && comment > line.LastIndexOf('"')) line = line.Substring(0, comment);
            int space = line.IndexOf(' ');
            if (space < 1 || line[0] == '#') continue;
            string key = line.Substring(0, space);
            string value = line.Substring(space + 1);
            if (key.Equals("newmtl", StringComparison.OrdinalIgnoreCase))
            {
                Finish();
                name = value;
            }
            else if (name != null) fields[key] = value;
        }
        Finish();
        return materials;
    }

    private static bool Number(string text, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
        && float.IsFinite(value);

    private sealed class Map
    {
        public Texture2D texture;
        public Vector2 scale = Vector2.one;
        public Vector2 offset;
        public float bump = 1;
        public string channel;

        public float Scalar(Color sample) => channel switch
        {
            "g" => sample.g,
            "b" => sample.b,
            "m" or "a" => sample.a,
            "l" => sample.grayscale,
            _ => sample.r
        };
    }

    private Map ReadMap(string statement, bool normal = false)
    {
        if (statement == null) return null;
        var args = statement.Split(' ');
        var map = new Map();
        bool clamp = false;
        int i = 0;
        while (i < args.Length && args[i].StartsWith("-", StringComparison.Ordinal))
        {
            string option = args[i++];
            if (i == args.Length) return null;
            if (option == "-s" || option == "-o" || option == "-t")
            {
                var vector = option == "-s" ? Vector2.one : Vector2.zero;
                for (int axis = 0; axis < 3 && i < args.Length && Number(args[i], out float v); ++axis, ++i)
                    if (axis < 2) vector[axis] = v;
                if (option == "-s") map.scale = vector;
                if (option == "-o") map.offset = vector;
                continue;
            }
            string argument = args[i++];
            switch (option)
            {
                case "-bm": if (Number(argument, out float strength)) map.bump = strength; break;
                case "-clamp": clamp = argument == "on"; break;
                case "-imfchan": map.channel = argument; break;
                case "-mm": ++i; break;
            }
        }
        if (i >= args.Length) return null;
        string path = string.Join(" ", args, i, args.Length - i).Trim('"')
            .Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        map.texture = TextureLoadFunction(path, normal);
        if (!map.texture) return null;
        if (clamp) map.texture.wrapMode = TextureWrapMode.Clamp;
        if (Path.GetExtension(path).Equals(".dds", StringComparison.OrdinalIgnoreCase))
            map.scale.y *= -1;
        return map;
    }

    private Material CreateMaterial(string name, Dictionary<string, string> fields)
    {
        string Field(string key) => fields.TryGetValue(key, out string value) ? value : null;
        float Scalar(string key, float fallback)
        {
            var text = Field(key);
            return text != null && Number(text.Split(' ')[0], out float value) ? value : fallback;
        }
        Color Rgb(string key, Color fallback)
        {
            var values = Field(key)?.Split(' ');
            if (values == null || !Number(values[0], out float red)) return fallback;
            if (values.Length == 1) return new Color(red, red, red);
            return values.Length >= 3 && Number(values[1], out float green) && Number(values[2], out float blue)
                ? new Color(red, green, blue) : fallback;
        }

        var albedo = ReadMap(Field("map_Kd"));
        var opacity = ReadMap(Field("map_d"));
        var bump = ReadMap(Field("map_Bump") ?? Field("bump"), true);
        var occlusion = ReadMap(Field("map_AO"));
        bool explicitEmission = fields.ContainsKey("Ke") || fields.ContainsKey("map_Ke");
        var emission = ReadMap(Field(explicitEmission ? "map_Ke" : "map_Ka"));

        // Use the selected legacy workflow unless the file explicitly specifies metalness.
        var metal = ReadMap(Field("map_Pm"));
        bool metallic = metal != null || fields.ContainsKey("Pm") || !VizardGUISettings.UseDefaultSpecularShader;
        var reflectance = metallic ? metal : ReadMap(Field("map_Ks"));
        var gloss = ReadMap(Field("map_Pr"));
        bool roughness = gloss != null || fields.ContainsKey("Pr");
        if (!roughness) gloss = ReadMap(Field("map_Ns"));

        var material = new Material(Shader.Find(metallic ? "Standard" : "Standard (Specular setup)")) { name = name };
        AlignCoordinates(material, albedo, opacity, bump, emission, reflectance, gloss, occlusion);

        var color = Rgb("Kd", Color.white);
        color.a = Mathf.Clamp01(Scalar("d", 1 - Scalar("Tr", 0)));
        material.color = color;
        var diffuse = Diffuse(albedo, opacity);
        if (diffuse) material.mainTexture = Keep(diffuse);
        if (color.a < 1 || opacity != null || (diffuse && (diffuse.format == TextureFormat.DXT5 ||
            diffuse.format == TextureFormat.ARGB32 || diffuse.format == TextureFormat.RGBA32)))
            OBJLoaderHelper.EnableMaterialTransparency(material);

        if (bump != null)
        {
            material.SetTexture("_BumpMap", Keep(bump.texture));
            material.SetFloat("_BumpScale", bump.bump);
            material.EnableKeyword("_NORMALMAP");
        }

        if (occlusion != null)
        {
            // Keep map_Ka's legacy meaning. Only an explicit map_AO supplies occlusion.
            var pixels = occlusion.texture.GetPixels32();
            for (int i = 0; i < pixels.Length; ++i)
                pixels[i] = new Color(0, occlusion.Scalar(pixels[i]), 0);
            material.SetTexture("_OcclusionMap",
                MakeTexture(occlusion.texture, pixels, TextureFormat.RGB24, true));
        }

        // Keep the legacy weak Ka response for existing Vizard recordings.
        if (explicitEmission || fields.ContainsKey("Ka") || emission != null)
        {
            var light = explicitEmission ? Rgb("Ke", emission != null ? Color.white : Color.black)
                : Rgb("Ka", Color.black) * .05f;
            light.a = 1;
            if (explicitEmission && light.maxColorComponent > 0) material.SetOverrideTag(EmissionTag, "true");
            material.SetColor("_EmissionColor", light);
            if (emission != null) material.SetTexture("_EmissionMap", Keep(emission.texture));
            if (light.maxColorComponent > 0) material.EnableKeyword("_EMISSION");
        }

        float factor = Mathf.Clamp01(roughness ? Scalar("Pr", 1) :
            Scalar("Ns", gloss != null ? 1000 : 500) / 1000f);
        float smoothness = roughness ? 1 - factor : factor;
        material.SetFloat("_Glossiness", smoothness);
        float level = Mathf.Clamp01(Scalar("Pm", metal != null ? 1 : 0));
        Color specular = metallic ? new Color(level, 0, 0) :
            Rgb("Ks", reflectance != null ? Color.white : material.GetColor("_SpecColor"));
        if (metallic) material.SetFloat("_Metallic", level);
        else material.SetColor("_SpecColor", specular);
        if (reflectance != null || gloss != null)
        {
            var packed = Surface(reflectance, gloss, specular, factor, roughness, metallic);
            material.SetTexture(metallic ? "_MetallicGlossMap" : "_SpecGlossMap", packed);
            material.SetFloat("_GlossMapScale", 1);
            material.EnableKeyword(metallic ? "_METALLICGLOSSMAP" : "_SPECGLOSSMAP");
        }
        return material;
    }

    private Texture2D Keep(Texture2D texture)
    {
        temporary.Remove(texture);
        return texture;
    }

    // Standard has a single UV transform. Use it directly when possible. For
    // independent map transforms, resample over the unit tile at import time.
    private void AlignCoordinates(Material material, params Map[] maps)
    {
        var first = Array.Find(maps, m => m != null);
        if (first == null) return;
        if (Array.TrueForAll(maps, m => m == null || (m.scale == first.scale && m.offset == first.offset)))
        {
            material.mainTextureScale = first.scale;
            material.mainTextureOffset = first.offset;
            return;
        }
        foreach (var map in maps)
        {
            if (map == null || (map.scale == Vector2.one && map.offset == Vector2.zero)) continue;
            var source = map.texture;
            int width = source.width, height = source.height;
            var data = new Color32[width * height];
            for (int y = 0; y < height; ++y)
            for (int x = 0; x < width; ++x)
            {
                // GetPixelBilinear locates the first texel center at (0, 0).
                float u = ((x + .5f) * map.scale.x - .5f) / width + map.offset.x;
                float v = ((y + .5f) * map.scale.y - .5f) / height + map.offset.y;
                data[y * width + x] = source.GetPixelBilinear(u, v);
            }
            map.texture = MakeTexture(source, data, source.format == TextureFormat.RGB24 ?
                TextureFormat.RGB24 : TextureFormat.RGBA32, !source.isDataSRGB);
            temporary.Add(map.texture);
        }
    }

    private static Texture2D MakeTexture(Texture2D source, Color32[] data, TextureFormat format, bool linear)
    {
        var texture = new Texture2D(source.width, source.height, format, true, linear)
        {
            name = source.name, wrapMode = source.wrapMode
        };
        texture.SetPixels32(data);
        texture.Apply();
        return texture;
    }

    private static Texture2D LargerMap(Map a, Map b)
    {
        if (a == null) return b.texture;
        if (b == null) return a.texture;
        return a.texture.width * a.texture.height >= b.texture.width * b.texture.height ? a.texture : b.texture;
    }

    private static Color32[] Samples(Map map, Texture2D target)
    {
        if (map == null) return null;
        int w = target.width, h = target.height;
        if (map.texture.width == w && map.texture.height == h) return map.texture.GetPixels32();
        var samples = new Color32[w * h];
        for (int y = 0; y < h; ++y)
        for (int x = 0; x < w; ++x)
            samples[y * w + x] = map.texture.GetPixelBilinear((x + .5f) / w - .5f / map.texture.width,
                (y + .5f) / h - .5f / map.texture.height);
        return samples;
    }

    private static Texture2D Diffuse(Map albedo, Map opacity)
    {
        if (opacity == null) return albedo?.texture;
        var source = LargerMap(albedo, opacity);
        var pixels = Samples(opacity, source);
        var colors = Samples(albedo, source);
        for (int i = 0; i < pixels.Length; ++i)
        {
            Color color = colors == null ? Color.white : (Color)colors[i];
            color.a *= opacity.Scalar(pixels[i]);
            pixels[i] = color;
        }
        return MakeTexture(source, pixels, TextureFormat.RGBA32, false);
    }

    // Standard reads RGB specular or red metalness, with smoothness in alpha.
    private static Texture2D Surface(Map reflectance, Map gloss, Color tint, float factor,
        bool roughness, bool metallic)
    {
        var source = LargerMap(reflectance, gloss);
        var rgb = Samples(reflectance, source);
        var mask = Samples(gloss, source);
        var data = rgb ?? mask;
        for (int i = 0; i < data.Length; ++i)
        {
            Color color = tint;
            if (rgb != null)
            {
                if (metallic) color.r *= reflectance.Scalar(rgb[i]);
                else color *= (Color)rgb[i];
            }
            float value = mask == null ? factor : factor * gloss.Scalar(mask[i]);
            color.a = roughness ? 1 - value : value;
            data[i] = color;
        }
        return MakeTexture(source, data, TextureFormat.RGBA32, metallic);
    }
}
