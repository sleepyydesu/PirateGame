using System;
using System.Text;
using UnityEngine;
using UnityEditor;
using Newtonsoft.Json.Linq;

// Read-only probe: dumps the worst underside-clearance columns for one paving object so the
// real cause of the gap (tilt, lumpy underside, raised rim) can be identified.
public static class DiagnosePaving
{
    const float X0 = 2178.7f;
    const float Z0 = 1001.4f;

    public static string Execute(JObject args)
    {
        string want = "Courtyard paving 1.2";
        if (args != null && args["name"] != null) want = (string)args["name"];

        Terrain T = null;
        foreach (Terrain t in UnityEngine.Object.FindObjectsOfType<Terrain>()) if (t.name == "Island1") T = t;

        GameObject grp = GameObject.Find("Island1/04 - Processional paving (2)");
        Transform c = null;
        for (int i = 0; i < grp.transform.childCount; i++)
            if (grp.transform.GetChild(i).name == want) { c = grp.transform.GetChild(i); break; }
        if (c == null) return "not found: " + want;

        MeshFilter mf = c.GetComponent<MeshFilter>();
        Mesh m = mf.sharedMesh;
        Vector3[] v = m.vertices;
        int[] tri = m.triangles;
        Matrix4x4 M4 = mf.transform.localToWorldMatrix;
        Vector3[] w = new Vector3[v.Length];
        for (int k = 0; k < v.Length; k++) w[k] = M4.MultiplyPoint3x4(v[k]);

        float minx = 1e9f, maxx = -1e9f, minz = 1e9f, maxz = -1e9f, miny = 1e9f, maxy = -1e9f;
        for (int i = 0; i < w.Length; i++)
        {
            if (w[i].x < minx) minx = w[i].x; if (w[i].x > maxx) maxx = w[i].x;
            if (w[i].z < minz) minz = w[i].z; if (w[i].z > maxz) maxz = w[i].z;
            if (w[i].y < miny) miny = w[i].y; if (w[i].y > maxy) maxy = w[i].y;
        }

        float cell = 0.25f;
        int gw = Mathf.Clamp(Mathf.CeilToInt((maxx - minx) / cell) + 1, 2, 400);
        int gh = Mathf.Clamp(Mathf.CeilToInt((maxz - minz) / cell) + 1, 2, 400);
        float[] bot = new float[gw * gh];
        float[] top = new float[gw * gh];
        bool[] cov = new bool[gw * gh];
        int[] hit = new int[gw * gh];
        for (int k = 0; k < bot.Length; k++) { bot[k] = 1e9f; top[k] = -1e9f; }

        for (int t = 0; t + 2 < tri.Length; t += 3)
        {
            Vector3 p0 = w[tri[t]], p1 = w[tri[t + 1]], p2 = w[tri[t + 2]];
            float a1 = Mathf.Min(p0.x, Mathf.Min(p1.x, p2.x)), a2 = Mathf.Max(p0.x, Mathf.Max(p1.x, p2.x));
            float b1 = Mathf.Min(p0.z, Mathf.Min(p1.z, p2.z)), b2 = Mathf.Max(p0.z, Mathf.Max(p1.z, p2.z));
            int i0 = Mathf.Clamp(Mathf.FloorToInt((a1 - minx) / cell), 0, gw - 1);
            int i1 = Mathf.Clamp(Mathf.CeilToInt((a2 - minx) / cell), 0, gw - 1);
            int j0 = Mathf.Clamp(Mathf.FloorToInt((b1 - minz) / cell), 0, gh - 1);
            int j1 = Mathf.Clamp(Mathf.CeilToInt((b2 - minz) / cell), 0, gh - 1);
            float den = (p1.z - p2.z) * (p0.x - p2.x) + (p2.x - p1.x) * (p0.z - p2.z);
            if (Mathf.Abs(den) < 1e-9f) continue;
            for (int ii = i0; ii <= i1; ii++)
            {
                float px = minx + ii * cell;
                for (int jj = j0; jj <= j1; jj++)
                {
                    float pz = minz + jj * cell;
                    float w0 = ((p1.z - p2.z) * (px - p2.x) + (p2.x - p1.x) * (pz - p2.z)) / den;
                    float w1 = ((p2.z - p0.z) * (px - p2.x) + (p0.x - p2.x) * (pz - p2.z)) / den;
                    float w2 = 1f - w0 - w1;
                    if (w0 < -0.05f || w1 < -0.05f || w2 < -0.05f) continue;
                    float y = w0 * p0.y + w1 * p1.y + w2 * p2.y;
                    int idx = jj * gw + ii;
                    if (y < bot[idx]) bot[idx] = y;
                    if (y > top[idx]) top[idx] = y;
                    cov[idx] = true;
                    hit[idx]++;
                }
            }
        }

        StringBuilder sb = new StringBuilder();
        sb.AppendLine(want + "  tris=" + (tri.Length / 3) + " verts=" + v.Length);
        sb.AppendLine("world AABB x " + minx.ToString("F2") + ".." + maxx.ToString("F2") + "  z " + minz.ToString("F2") + ".." + maxz.ToString("F2") + "  y " + miny.ToString("F2") + ".." + maxy.ToString("F2"));
        sb.AppendLine("ground under transform=" + T.SampleHeight(c.position).ToString("F3") + "  transform.y=" + c.position.y.ToString("F3"));

        int covered = 0;
        for (int k = 0; k < cov.Length; k++) if (cov[k]) covered++;

        // Collect floats and look at the 14 worst columns.
        int show = 14;
        float[] bf = new float[show]; float[] bt = new float[show]; float[] bg = new float[show];
        int[] bi = new int[show]; int[] bj = new int[show]; int[] bh = new int[show];
        for (int k = 0; k < show; k++) { bf[k] = -1e9f; }
        int rimCount = 0;
        for (int jj = 0; jj < gh; jj++)
        {
            for (int ii = 0; ii < gw; ii++)
            {
                int idx = jj * gw + ii;
                if (!cov[idx]) continue;
                float px = minx + ii * cell, pz = minz + jj * cell;
                float g = T.SampleHeight(new Vector3(px, 0f, pz));
                float f = bot[idx] - g;
                bool rim = false;
                for (int dj = -2; dj <= 2 && !rim; dj++)
                    for (int di = -2; di <= 2 && !rim; di++)
                    {
                        int ni = ii + di, nj = jj + dj;
                        if (ni < 0 || nj < 0 || ni >= gw || nj >= gh || !cov[nj * gw + ni]) rim = true;
                    }
                if (rim) rimCount++;
                for (int k = 0; k < show; k++)
                {
                    if (f > bf[k])
                    {
                        for (int q = show - 1; q > k; q--) { bf[q] = bf[q - 1]; bt[q] = bt[q - 1]; bg[q] = bg[q - 1]; bi[q] = bi[q - 1]; bj[q] = bj[q - 1]; bh[q] = bh[q - 1]; }
                        bf[k] = f; bt[k] = top[idx]; bg[k] = g; bi[k] = ii; bj[k] = jj; bh[k] = hit[idx];
                        break;
                    }
                }
            }
        }
        sb.AppendLine("covered=" + covered + " rim=" + rimCount + "  grid=" + gw + "x" + gh + " cell=" + cell);
        sb.AppendLine("worst columns (float / topAbove / thickness / tris / rim / px,pz):");
        for (int k = 0; k < show && bf[k] > -1e8f; k++)
        {
            float px = minx + bi[k] * cell, pz = minz + bj[k] * cell;
            bool rim = false;
            for (int dj = -2; dj <= 2 && !rim; dj++)
                for (int di = -2; di <= 2 && !rim; di++)
                {
                    int ni = bi[k] + di, nj = bj[k] + dj;
                    if (ni < 0 || nj < 0 || ni >= gw || nj >= gh || !cov[nj * gw + ni]) rim = true;
                }
            sb.AppendLine("  float=" + bf[k].ToString("F3").PadRight(7)
                + " topAbove=" + (bt[k] - bg[k]).ToString("F3").PadRight(7)
                + " thick=" + (bt[k] - (bf[k] + bg[k])).ToString("F3").PadRight(7)
                + " tris=" + bh[k].ToString().PadRight(4)
                + " rim=" + (rim ? "Y" : "n")
                + "  (" + px.ToString("F1") + "," + pz.ToString("F1") + ")");
        }
        return sb.ToString();
    }
}
