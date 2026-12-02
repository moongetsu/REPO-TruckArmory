#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace TruckArmory;

internal static class ObjModelLoader
{
    private static readonly Dictionary<string, (Mesh mesh, Material[] mats)> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static GameObject? LoadEmbeddedRack(string name = "TruckArmoryRack3D")
        => LoadEmbedded("truck_armory_rack.obj", "truck_armory_rack.mtl", name);

    private static GameObject? LoadEmbedded(string objSuffix, string mtlSuffix, string name)
    {
        if (Cache.TryGetValue(objSuffix, out var cached) && cached.mesh != null)
        {
            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = cached.mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = cached.mats;
            return go;
        }

        var asm = Assembly.GetExecutingAssembly();
        string? objText = ReadEmbedded(asm, objSuffix);
        string? mtlText = ReadEmbedded(asm, mtlSuffix);
        if (string.IsNullOrEmpty(objText))
            return null;

        var mats = !string.IsNullOrEmpty(mtlText) ? ParseMtl(mtlText) : new Dictionary<string, Material>();
        var created = ParseObj(name, objText, mats);
        var mf = created.GetComponent<MeshFilter>();
        var mr = created.GetComponent<MeshRenderer>();
        if (mf != null && mr != null && mf.sharedMesh != null)
        {
            mf.sharedMesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            foreach (var m in mr.sharedMaterials)
            {
                if (m == null) continue;
                m.hideFlags = HideFlags.DontUnloadUnusedAsset;
                if (m.mainTexture != null)
                    m.mainTexture.hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            Cache[objSuffix] = (mf.sharedMesh, mr.sharedMaterials);
        }
        return created;
    }

    private static string? ReadEmbedded(Assembly asm, string suffix)
    {
        foreach (var res in asm.GetManifestResourceNames())
        {
            if (res.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                using var s = asm.GetManifestResourceStream(res);
                if (s == null) return null;
                using var r = new StreamReader(s);
                return r.ReadToEnd();
            }
        }
        return null;
    }

    private static Texture2D CreatePegboardTexture(Color baseColor)
    {
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Point
        };

        Color holeCol = new Color(0.03f, 0.035f, 0.04f, 1f);
        Color rimCol  = new Color(0.20f, 0.23f, 0.26f, 1f);
        Color grime   = new Color(0.08f, 0.09f, 0.10f, 1f);

        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size;
                float v = y / (float)size;
                float n = Mathf.PerlinNoise(u * 6f + 1.3f, v * 6f + 4.7f);
                Color c = Color.Lerp(baseColor, grime, Mathf.Clamp01((n - 0.45f) * 0.45f));

                // Clean evenly spaced pegboard holes (16px grid)
                int gx = x % 16;
                int gy = y % 16;
                float dx = gx - 7.5f;
                float dy = gy - 7.5f;
                float d2 = dx * dx + dy * dy;
                if (d2 <= 5.0f)
                    c = holeCol;
                else if (d2 <= 9.0f && dy < 0f)
                    c = Color.Lerp(c, rimCol, 0.35f);

                c.a = 1f;
                pixels[y * size + x] = c;
            }
        }
        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }

    private static Texture2D CreateRustyTexture(Color baseColor, float rustAmount, float grimeAmount, int seed)
    {
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Point
        };

        Color rustDark = new Color(0.26f, 0.12f, 0.06f, 1f);
        Color rustMid  = new Color(0.45f, 0.21f, 0.09f, 1f);
        Color grime    = new Color(0.07f, 0.08f, 0.07f, 1f);

        float ox = (seed * 37.1f) % 100f;
        float oy = (seed * 53.7f) % 100f;

        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size;
                float v = y / (float)size;

                float n1 = Mathf.PerlinNoise(u * 4.5f + ox, v * 4.5f + oy);
                float n2 = Mathf.PerlinNoise(u * 11f + ox * 1.7f, v * 11f + oy * 1.3f);
                float n3 = Mathf.PerlinNoise(u * 24f + ox * 2.3f, v * 24f + oy * 2.1f);
                float noise = n1 * 0.55f + n2 * 0.30f + n3 * 0.15f;
                float streak = Mathf.PerlinNoise(u * 14f + ox, v * 2.5f + oy);

                Color c = baseColor;
                float gMask = Mathf.Clamp01((streak - 0.35f) * 1.6f) * grimeAmount;
                c = Color.Lerp(c, grime, gMask);

                if (rustAmount > 0.01f)
                {
                    float rMask = Mathf.Clamp01((noise - (0.58f - rustAmount * 0.28f)) * 4.2f) * rustAmount;
                    Color rCol = Color.Lerp(rustDark, rustMid, n2);
                    c = Color.Lerp(c, rCol, rMask);
                }

                float grit = (n3 - 0.5f) * 0.10f;
                c.r = Mathf.Clamp01(c.r + grit);
                c.g = Mathf.Clamp01(c.g + grit);
                c.b = Mathf.Clamp01(c.b + grit);
                c.a = 1f;

                pixels[y * size + x] = c;
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();
        return tex;
    }

    private static Dictionary<string, Material> ParseMtl(string mtlText)
    {
        var map = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
        Shader shader = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");

        Material? cur = null;
        string curName = "";
        Color curKd = Color.gray;
        int matIdx = 0;

        void FinalizeCurrent()
        {
            if (cur == null) return;
            Texture2D tex;
            if (curName.Contains("Gunmetal"))
            {
                tex = CreatePegboardTexture(curKd);
            }
            else
            {
                float rust = 0.14f, grime = 0.25f;
                if (curName.Contains("Rubber"))            { rust = 0.04f; grime = 0.25f; }
                else if (curName.Contains("HazardYellow")) { rust = 0.12f; grime = 0.20f; }
                else if (curName.Contains("Steel"))        { rust = 0.15f; grime = 0.22f; }
                tex = CreateRustyTexture(curKd, rust, grime, ++matIdx);
            }

            if (cur.HasProperty("_MainTex")) cur.SetTexture("_MainTex", tex);
            if (cur.HasProperty("_Color")) cur.SetColor("_Color", Color.white);
            if (cur.HasProperty("_Glossiness")) cur.SetFloat("_Glossiness", 0.24f);
            if (cur.HasProperty("_Metallic")) cur.SetFloat("_Metallic", 0.32f);
        }

        foreach (var raw in mtlText.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 2) continue;

            switch (p[0].ToLowerInvariant())
            {
                case "newmtl":
                    FinalizeCurrent();
                    curName = p[1];
                    curKd = Color.gray;
                    cur = new Material(shader) { name = curName };
                    map[curName] = cur;
                    break;
                case "kd":
                    if (cur != null && p.Length >= 4 && TryColor(p, out Color kd))
                    {
                        curKd = kd;
                        if (cur.HasProperty("_Color")) cur.SetColor("_Color", kd);
                    }
                    break;
            }
        }
        FinalizeCurrent();
        return map;
    }

    private static bool TryColor(string[] p, out Color c)
    {
        c = Color.white;
        if (float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float r) &&
            float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float g) &&
            float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float b))
        {
            c = new Color(r, g, b, 1f);
            return true;
        }
        return false;
    }

    private static GameObject ParseObj(string name, string objText, Dictionary<string, Material> matMap)
    {
        var rawV = new List<Vector3>();
        var rawUV = new List<Vector2>();
        var rawN = new List<Vector3>();
        var finalV = new List<Vector3>();
        var finalUV = new List<Vector2>();
        var finalN = new List<Vector3>();
        var submeshTris = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        var matOrder = new List<string>();

        string curMat = "default";
        foreach (var raw in objText.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var p = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 2) continue;

            if (p[0] == "v" && p.Length >= 4)
            {
                float x = float.Parse(p[1], CultureInfo.InvariantCulture);
                float y = float.Parse(p[2], CultureInfo.InvariantCulture);
                float z = float.Parse(p[3], CultureInfo.InvariantCulture);
                rawV.Add(new Vector3(-x, y, z));
            }
            else if (p[0] == "vt" && p.Length >= 3)
            {
                float u = float.Parse(p[1], CultureInfo.InvariantCulture);
                float v = float.Parse(p[2], CultureInfo.InvariantCulture);
                rawUV.Add(new Vector2(u, v));
            }
            else if (p[0] == "vn" && p.Length >= 4)
            {
                float x = float.Parse(p[1], CultureInfo.InvariantCulture);
                float y = float.Parse(p[2], CultureInfo.InvariantCulture);
                float z = float.Parse(p[3], CultureInfo.InvariantCulture);
                rawN.Add(new Vector3(-x, y, z));
            }
            else if (p[0] == "usemtl")
            {
                curMat = p[1];
                if (!submeshTris.ContainsKey(curMat))
                {
                    submeshTris[curMat] = new List<int>();
                    matOrder.Add(curMat);
                }
            }
            else if (p[0] == "f" && p.Length >= 4)
            {
                if (!submeshTris.ContainsKey(curMat))
                {
                    submeshTris[curMat] = new List<int>();
                    matOrder.Add(curMat);
                }
                var tris = submeshTris[curMat];
                int baseIdx = finalV.Count;
                int count = p.Length - 1;
                for (int i = 1; i <= count; i++)
                {
                    var seg = p[i].Split('/');
                    int vi = int.Parse(seg[0], CultureInfo.InvariantCulture) - 1;
                    finalV.Add(vi >= 0 && vi < rawV.Count ? rawV[vi] : Vector3.zero);
                    if (seg.Length >= 2 && int.TryParse(seg[1], out int uvi) && uvi - 1 >= 0 && uvi - 1 < rawUV.Count)
                        finalUV.Add(rawUV[uvi - 1]);
                    else
                        finalUV.Add(Vector2.zero);
                    if (seg.Length >= 3 && int.TryParse(seg[2], out int ni) && ni - 1 >= 0 && ni - 1 < rawN.Count)
                        finalN.Add(rawN[ni - 1]);
                    else
                        finalN.Add(Vector3.up);
                }
                for (int i = 1; i < count - 1; i++)
                {
                    tris.Add(baseIdx);
                    tris.Add(baseIdx + i + 1);
                    tris.Add(baseIdx + i);
                }
            }
        }

        var mesh = new Mesh { name = name };
        mesh.SetVertices(finalV);
        mesh.SetUVs(0, finalUV);
        mesh.SetNormals(finalN);
        mesh.subMeshCount = matOrder.Count;

        var mats = new Material[matOrder.Count];
        Shader fallback = Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
        for (int i = 0; i < matOrder.Count; i++)
        {
            mesh.SetTriangles(submeshTris[matOrder[i]], i);
            mats[i] = matMap.TryGetValue(matOrder[i], out var m) ? m : new Material(fallback);
        }
        mesh.RecalculateBounds();

        var go = new GameObject(name);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterials = mats;
        return go;
    }
}
