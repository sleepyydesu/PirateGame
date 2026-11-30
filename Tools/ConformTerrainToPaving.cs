using System;
using System.Text;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Newtonsoft.Json.Linq;

// Sculpts the Island1 terrain so the ground meets the courtyard paving instead of sitting a
// flat 0.20 m below it.
//
// The paving meshes are effectively flat plates whose rims are zero-thickness, so no vertical
// move of a stone can close the gap under its edge without burying the whole plate. The fix is
// to bring the dirt up to the stone: every terrain texel takes the height of the paving above
// it, is biased to the highest nearby stone (burial is acceptable, floating is not), is clamped
// to the fitted paving plane so decorative lumps emerge from the ground rather than mounding it,
// and then fades back to the untouched terrain over a skirt measured from the paving outline.
public static class ConformTerrainToPaving
{
    const float X0 = 2178.7f;
    const float Z0 = 1001.4f;
    const float Xmin = 2147.95f, Xmax = 2202.45f;
    const float Zmin = 976.80f, Zmax = 1022.00f;

    const float Recess = 0.03f;      // how far the dirt sits below the paving surface
    const int FillPasses = 4;        // how far the plaza height is carried past the paving edge
    const int MaxPasses = 0;         // bias toward the highest nearby stone (0 = off)
    const int MedianRad = 4;         // texels; must exceed the width of a decorative lump

    static GameObject Island()
    {
        foreach (GameObject go in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            if (go.name == "Island1") return go;
        return null;
    }

    static Transform FindChild(GameObject root, string name)
    {
        for (int i = 0; i < root.transform.childCount; i++)
            if (root.transform.GetChild(i).name == name) return root.transform.GetChild(i);
        return null;
    }

    static float Smooth(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    // Solves the 3x3 system for y = a + b*(x-X0) + c*(z-Z0).
    static bool Solve(double[,] A, double[] B, out double a, out double b, out double c)
    {
        a = b = c = 0.0;
        double det = A[0,0]*(A[1,1]*A[2,2]-A[1,2]*A[2,1]) - A[0,1]*(A[1,0]*A[2,2]-A[1,2]*A[2,0]) + A[0,2]*(A[1,0]*A[2,1]-A[1,1]*A[2,0]);
        if (Math.Abs(det) < 1e-9) return false;
        double[] s = new double[3];
        for (int k = 0; k < 3; k++)
        {
            double[,] M = new double[3, 3];
            for (int p = 0; p < 3; p++) for (int q = 0; q < 3; q++) M[p, q] = (q == k) ? B[p] : A[p, q];
            s[k] = (M[0,0]*(M[1,1]*M[2,2]-M[1,2]*M[2,1]) - M[0,1]*(M[1,0]*M[2,2]-M[1,2]*M[2,0]) + M[0,2]*(M[1,0]*M[2,1]-M[1,1]*M[2,0])) / det;
        }
        a = s[0]; b = s[1]; c = s[2];
        return true;
    }

    public static string Execute(JObject args)
    {
        bool apply = false;
        float recess = Recess;
        int maxPasses = MaxPasses;
        int medianRad = MedianRad;
        if (args != null)
        {
            if (args["apply"] != null) apply = (bool)args["apply"];
            if (args["recess"] != null) recess = (float)args["recess"];
            if (args["maxpass"] != null) maxPasses = (int)args["maxpass"];
            if (args["rad"] != null) medianRad = (int)args["rad"];
        }

        GameObject isl = Island();
        if (isl == null) return "ERROR: Island1 not found.";
        Transform group = FindChild(isl, "04 - Processional paving (2)");
        if (group == null) return "ERROR: paving group not found.";
        Terrain T = null;
        foreach (Terrain t in UnityEngine.Object.FindObjectsOfType<Terrain>()) if (t.name == "Island1") T = t;
        if (T == null) return "ERROR: Island1 terrain not found.";

        TerrainData td = T.terrainData;
        Vector3 tp = T.transform.position;
        Vector3 size = td.size;
        int res = td.heightmapResolution;
        float stepX = size.x / (res - 1);
        float stepZ = size.z / (res - 1);

        int xBase = Mathf.Max(0, Mathf.FloorToInt((Xmin - 8f - tp.x) / stepX) - 1);
        int yBase = Mathf.Max(0, Mathf.FloorToInt((Zmin - 8f - tp.z) / stepZ) - 1);
        int xEnd = Mathf.Min(res - 1, Mathf.CeilToInt((Xmax + 8f - tp.x) / stepX) + 1);
        int yEnd = Mathf.Min(res - 1, Mathf.CeilToInt((Zmax + 8f - tp.z) / stepZ) + 1);
        int w = xEnd - xBase + 1;
        int h = yEnd - yBase + 1;

        StringBuilder sb = new StringBuilder();
        sb.AppendLine((apply ? "APPLY" : "DRY RUN") + " v4-flatmedian recess=" + recess.ToString("F3")
            + " maxpass=" + maxPasses + " rad=" + medianRad
            + " window=" + w + "x" + h + " base=(" + xBase + "," + yBase + ") texel=" + stepX.ToString("F3") + "x" + stepZ.ToString("F3"));

        // ---- 1. paving surface per texel, from up-facing triangles only ----
        float[] surf = new float[w * h];
        bool[] has = new bool[w * h];
        int[] fillPass = new int[w * h];
        for (int k = 0; k < surf.Length; k++) { surf[k] = -1e9f; fillPass[k] = -1; }

        double[,] PA = new double[3, 3];
        double[] PB = new double[3];
        double pArea = 0.0;
        int pavedObjects = 0, keptUp = 0;

        for (int ci = 0; ci < group.childCount; ci++)
        {
            Transform c = group.GetChild(ci);
            bool isStone = c.name.StartsWith("Courtyard paving");
            bool isSeal = c.name.StartsWith("Weathered sun seal");
            if (!isStone && !isSeal) continue;
            MeshFilter mf = c.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            pavedObjects++;

            Mesh m = mf.sharedMesh;
            Vector3[] v = m.vertices;
            int[] tri = m.triangles;
            Matrix4x4 M4 = mf.transform.localToWorldMatrix;
            Vector3[] ws = new Vector3[v.Length];
            for (int k = 0; k < v.Length; k++) ws[k] = M4.MultiplyPoint3x4(v[k]);

            for (int t = 0; t + 2 < tri.Length; t += 3)
            {
                Vector3 p0 = ws[tri[t]];
                Vector3 p1 = ws[tri[t + 1]];
                Vector3 p2 = ws[tri[t + 2]];

                // Vertical side walls span a stone's full height and would lift the dirt to the
                // top of its tallest lump, so only the walking surface is sampled.
                Vector3 cross = Vector3.Cross(p1 - p0, p2 - p0);
                float area2 = cross.magnitude;
                if (area2 < 1e-6f) continue;
                if (Mathf.Abs(cross.y / area2) < 0.30f) continue;
                keptUp++;

                Vector3 cen = (p0 + p1 + p2) / 3f;
                double ar = area2 * 0.5;
                double[] row = new double[] { 1.0, cen.x - X0, cen.z - Z0 };
                for (int p = 0; p < 3; p++)
                {
                    for (int q = 0; q < 3; q++) PA[p, q] += row[p] * row[q] * ar;
                    PB[p] += row[p] * cen.y * ar;
                }
                pArea += ar;

                float tminx = Mathf.Min(p0.x, Mathf.Min(p1.x, p2.x));
                float tmaxx = Mathf.Max(p0.x, Mathf.Max(p1.x, p2.x));
                float tminz = Mathf.Min(p0.z, Mathf.Min(p1.z, p2.z));
                float tmaxz = Mathf.Max(p0.z, Mathf.Max(p1.z, p2.z));

                int i0 = Mathf.Max(0, Mathf.FloorToInt((tminx - tp.x) / stepX) - xBase - 1);
                int i1 = Mathf.Min(w - 1, Mathf.CeilToInt((tmaxx - tp.x) / stepX) - xBase + 1);
                int j0 = Mathf.Max(0, Mathf.FloorToInt((tminz - tp.z) / stepZ) - yBase - 1);
                int j1 = Mathf.Min(h - 1, Mathf.CeilToInt((tmaxz - tp.z) / stepZ) - yBase + 1);
                if (i1 < i0 || j1 < j0) continue;

                float den = (p1.z - p2.z) * (p0.x - p2.x) + (p2.x - p1.x) * (p0.z - p2.z);
                if (Mathf.Abs(den) < 1e-9f) continue;

                for (int xi = i0; xi <= i1; xi++)
                {
                    float px = tp.x + (xBase + xi) * stepX;
                    for (int yi = j0; yi <= j1; yi++)
                    {
                        float pz = tp.z + (yBase + yi) * stepZ;
                        float b0 = ((p1.z - p2.z) * (px - p2.x) + (p2.x - p1.x) * (pz - p2.z)) / den;
                        float b1 = ((p2.z - p0.z) * (px - p2.x) + (p0.x - p2.x) * (pz - p2.z)) / den;
                        float b2 = 1f - b0 - b1;
                        if (b0 < -0.02f || b1 < -0.02f || b2 < -0.02f) continue;
                        float y = b0 * p0.y + b1 * p1.y + b2 * p2.y;
                        int idx = yi * w + xi;
                        if (y > surf[idx]) surf[idx] = y;
                        has[idx] = true;
                    }
                }
            }
        }

        int covered = 0;
        for (int k = 0; k < has.Length; k++) if (has[k]) covered++;

        // Snapshot the raw per-texel plate top: the dirt must never stand above the stone that
        // actually covers that texel, or the paving grows dirt islands on top of itself.
        float[] plateTop = new float[w * h];
        bool[] plateHas = new bool[w * h];
        for (int k = 0; k < surf.Length; k++) { plateTop[k] = surf[k]; plateHas[k] = has[k]; }

        double pa = 0.0, pb = 0.0, pc = 0.0;
        if (pArea > 1.0) Solve(PA, PB, out pa, out pb, out pc);

        sb.AppendLine("kept upfacing tri=" + keptUp + "  paved objects=" + pavedObjects
            + "  texels covering paving=" + covered + "/" + (w * h));
        sb.AppendLine("paving plane = " + pa.ToString("F4") + " + " + pb.ToString("F5") + "*(x-" + X0 + ") + " + pc.ToString("F5") + "*(z-" + Z0 + ")");

        // ---- 2. fill joints and carry the plaza height outward, recording how far it reached ----
        for (int pass = 1; pass <= FillPasses; pass++)
        {
            float[] next = new float[w * h];
            bool[] nextHas = new bool[w * h];
            int[] nextPass = new int[w * h];
            for (int k = 0; k < surf.Length; k++) { next[k] = surf[k]; nextHas[k] = has[k]; nextPass[k] = fillPass[k]; }
            int filled = 0;
            for (int yi = 0; yi < h; yi++)
            {
                for (int xi = 0; xi < w; xi++)
                {
                    int idx = yi * w + xi;
                    if (has[idx]) continue;
                    float sum = 0f; int n = 0;
                    for (int dj = -1; dj <= 1; dj++)
                    {
                        for (int di = -1; di <= 1; di++)
                        {
                            int ni = xi + di, nj = yi + dj;
                            if (ni < 0 || nj < 0 || ni >= w || nj >= h) continue;
                            int nidx = nj * w + ni;
                            if (!has[nidx]) continue;
                            sum += surf[nidx]; n++;
                        }
                    }
                    if (n > 0) { next[idx] = sum / n; nextHas[idx] = true; nextPass[idx] = pass; filled++; }
                }
            }
            surf = next; has = nextHas; fillPass = nextPass;
            if (filled == 0) break;
        }

        // ---- 3. bias upward to the highest nearby stone: burial over floating ----
        for (int pass = 0; pass < maxPasses; pass++)
        {
            float[] next = new float[w * h];
            for (int k = 0; k < next.Length; k++) next[k] = surf[k];
            for (int yi = 0; yi < h; yi++)
            {
                for (int xi = 0; xi < w; xi++)
                {
                    int idx = yi * w + xi;
                    if (!has[idx]) continue;
                    float best = surf[idx];
                    for (int dj = -1; dj <= 1; dj++)
                    {
                        for (int di = -1; di <= 1; di++)
                        {
                            int ni = xi + di, nj = yi + dj;
                            if (ni < 0 || nj < 0 || ni >= w || nj >= h) continue;
                            int nidx = nj * w + ni;
                            if (has[nidx] && surf[nidx] > best) best = surf[nidx];
                        }
                    }
                    next[idx] = best;
                }
            }
            surf = next;
        }

        // ---- 3b. median filter: follow the local stone level, ignore decorative lumps ----
        // A max would drag the dirt up onto a 1 m lump; a plane would leave every stone that
        // stands above average hanging. The median rejects both.
        {
            float[] next = new float[w * h];
            for (int k = 0; k < next.Length; k++) next[k] = surf[k];
            int rad = medianRad;
            for (int yi = 0; yi < h; yi++)
            {
                for (int xi = 0; xi < w; xi++)
                {
                    int idx = yi * w + xi;
                    if (!has[idx]) continue;
                    int n = 0;
                    float[] vals = new float[(2 * rad + 1) * (2 * rad + 1)];
                    for (int dj = -rad; dj <= rad; dj++)
                    {
                        for (int di = -rad; di <= rad; di++)
                        {
                            int ni = xi + di, nj = yi + dj;
                            if (ni < 0 || nj < 0 || ni >= w || nj >= h) continue;
                            int nidx = nj * w + ni;
                            if (!has[nidx]) continue;
                            vals[n++] = surf[nidx];
                        }
                    }
                    if (n == 0) continue;
                    for (int p = 1; p < n; p++)
                    {
                        float kv = vals[p];
                        int q = p - 1;
                        while (q >= 0 && vals[q] > kv) { vals[q + 1] = vals[q]; q--; }
                        vals[q + 1] = kv;
                    }
                    next[idx] = vals[n / 2];
                }
            }
            surf = next;
        }

        // ---- 4. write the heights ----
        float[,] heights = td.GetHeights(xBase, yBase, w, h);
        float[,] outH = new float[h, w];
        float minDelta = 0f, maxDelta = 0f; double sumAbs = 0.0; int changed = 0;
        float maxDeltaX = 0f, maxDeltaZ = 0f;
        int exposed = 0, flush = 0, buried = 0;
        double sumExposure = 0.0;
        for (int yi = 0; yi < h; yi++)
        {
            float wz = tp.z + (yBase + yi) * stepZ;
            for (int xi = 0; xi < w; xi++)
            {
                float wx = tp.x + (xBase + xi) * stepX;
                int idx = yi * w + xi;
                float orig = tp.y + heights[yi, xi] * size.y;
                float final = orig;
                if (has[idx])
                {
                    // Measured against the CURRENT terrain, so this reports what the camera sees.
                    if (plateHas[idx])
                    {
                        float expo = plateTop[idx] - orig;
                        if (expo > 0.01f) { exposed++; sumExposure += expo; }
                        else if (expo > -0.01f) flush++;
                        else buried++;
                    }
                    // The median surface already tracks the local stone level, so a lump in the
                    // middle of a stone cannot lift the dirt and a stone standing above average
                    // still gets dirt under its edge.
                    double planeAt = pa + pb * (wx - X0) + pc * (wz - Z0);
                    float target = surf[idx] - recess;
                    if (target > (float)planeAt + 0.45f) target = (float)planeAt + 0.45f;

                    // Fade measured from the paving outline, not the courtyard rectangle,
                    // so the plaza never builds a berm out into the surrounding slope.
                    float wt = fillPass[idx] <= 0 ? 1f : 1f - Smooth((float)fillPass[idx] / FillPasses);
                    final = Mathf.Lerp(orig, target, wt);

                    // Never build a berm against the courtyard wall: only the plaza's own
                    // 0.16 m lift is wanted, not the surrounding slope filled up to match it.
                    final = Mathf.Clamp(final, orig - 0.35f, orig + 0.30f);

                    // Hard ceiling: dirt stays under the stone that covers this texel.
                    if (plateHas[idx])
                    {
                        float cap = plateTop[idx] - 0.005f;
                        if (final > cap) final = cap;
                    }
                }
                outH[yi, xi] = (final - tp.y) / size.y;
                float d = final - orig;
                if (Mathf.Abs(d) > 0.01f) changed++;
                if (d < minDelta) minDelta = d;
                if (d > maxDelta) { maxDelta = d; maxDeltaX = wx; maxDeltaZ = wz; }
                sumAbs += Mathf.Abs(d);
            }
        }
        sb.AppendLine("texels changed=" + changed + "/" + (w * h) + "  delta min=" + minDelta.ToString("F2")
            + " max=" + maxDelta.ToString("F2") + " at (" + maxDeltaX.ToString("F1") + "," + maxDeltaZ.ToString("F1") + ")"
            + "  meanAbs=" + (sumAbs / (w * h)).ToString("F3"));
        int coveredTexels = exposed + flush + buried;
        if (coveredTexels > 0)
            sb.AppendLine("paving texels exposed=" + (100 * exposed / coveredTexels) + "%  flush="
                + (100 * flush / coveredTexels) + "%  buried=" + (100 * buried / coveredTexels)
                + "%  meanExposure=" + (exposed > 0 ? (sumExposure / exposed).ToString("F3") : "-"));

        if (apply)
        {
            td.SetHeights(xBase, yBase, outH);
            T.Flush();
            EditorUtility.SetDirty(td);
            EditorSceneManager.MarkSceneDirty(isl.scene);
            AssetDatabase.SaveAssets();
            sb.AppendLine("terrain written and saved");
        }
        return sb.ToString();
    }
}
