using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Newtonsoft.Json.Linq;

// Sculpts the Island1 terrain flat across the courtyard to the plane the paving
// already follows, then seats every courtyard slab on that plane and drops the sun
// seal so its top face sits just proud of the paving.
//
// The paving stones are lumpy weathered blocks: each bounding-box peak sits 0.3-0.7 m
// above that stone's actual walking surface, so the fit and the seating both use the
// area-weighted mean of the up-facing triangles, not the bounding box. The terrain is
// then recessed `drop` below that surface so the joints read as earth-filled grooves.
public static class FlattenCourtyard
{
    const float X0 = 2178.7f;
    const float Z0 = 1001.4f;
    const float Xmin = 2147.95f, Xmax = 2202.45f;
    const float Zmin = 976.80f, Zmax = 1022.00f;
    const float SealProud = 0.05f;   // seal top surface above the paving plane
    const float UpFacing = 0.70f;    // world normal.y above this counts as top surface
    const string BackupPath = "Tools/CourtyardHeightBackup.txt";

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

    // Area-weighted mean world Y of the up-facing triangles, and their total area.
    static float MeanTopY(Renderer r, out float area)
    {
        area = 0f;
        MeshFilter mf = r.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return r.bounds.max.y;
        Mesh m = mf.sharedMesh;
        Vector3[] v = m.vertices;
        int[] tri = m.triangles;
        Transform tr = r.transform;
        float areaSum = 0f, ySum = 0f;
        for (int i = 0; i < tri.Length; i += 3)
        {
            Vector3 p0 = tr.TransformPoint(v[tri[i]]);
            Vector3 p1 = tr.TransformPoint(v[tri[i + 1]]);
            Vector3 p2 = tr.TransformPoint(v[tri[i + 2]]);
            Vector3 n = Vector3.Cross(p1 - p0, p2 - p0);
            float a = n.magnitude * 0.5f;
            if (a < 1e-5f) continue;
            n = n / (a * 2f);
            if (n.y < UpFacing) continue;
            ySum += ((p0.y + p1.y + p2.y) / 3f) * a;
            areaSum += a;
        }
        area = areaSum;
        return areaSum > 1e-5f ? ySum / areaSum : r.bounds.max.y;
    }

    // Least-squares plane through the stones' top surfaces: y = a + b*(x-X0) + c*(z-Z0)
    static void FitPlane(List<Renderer> slabs, out double a, out double b, out double c)
    {
        double[,] A = new double[3, 3];
        double[] B = new double[3];
        a = b = c = 0;
        for (int i = 0; i < slabs.Count; i++)
        {
            float ar;
            float top = MeanTopY(slabs[i], out ar);
            Bounds bd = slabs[i].bounds;
            double[] row = new double[] { 1.0, bd.center.x - X0, bd.center.z - Z0 };
            for (int p = 0; p < 3; p++)
            {
                for (int q = 0; q < 3; q++) A[p, q] += row[p] * row[q];
                B[p] += row[p] * top;
            }
        }
        double det = A[0,0]*(A[1,1]*A[2,2]-A[1,2]*A[2,1]) - A[0,1]*(A[1,0]*A[2,2]-A[1,2]*A[2,0]) + A[0,2]*(A[1,0]*A[2,1]-A[1,1]*A[2,0]);
        if (Math.Abs(det) < 1e-9) return;
        double[,] M = new double[3,3];
        double[] s = new double[3];
        for (int k = 0; k < 3; k++)
        {
            for (int p = 0; p < 3; p++) for (int q = 0; q < 3; q++) M[p,q] = (q == k) ? B[p] : A[p,q];
            s[k] = (M[0,0]*(M[1,1]*M[2,2]-M[1,2]*M[2,1]) - M[0,1]*(M[1,0]*M[2,2]-M[1,2]*M[2,0]) + M[0,2]*(M[1,0]*M[2,1]-M[1,1]*M[2,0])) / det;
        }
        a = s[0]; b = s[1]; c = s[2];
    }

    static double Plane(float x, float z, double a, double b, double c)
    {
        return a + b * (x - X0) + c * (z - Z0);
    }

    static float OutsideDistance(float x, float z)
    {
        float dx = Mathf.Max(Mathf.Max(Xmin - x, x - Xmax), 0f);
        float dz = Mathf.Max(Mathf.Max(Zmin - z, z - Zmax), 0f);
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    static float Smooth(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    public static string Execute(JObject args)
    {
        bool apply = false, restore = false, list = false;
        float skirt = 6f, drop = 0.20f;
        if (args != null)
        {
            if (args["apply"] != null) apply = (bool)args["apply"];
            if (args["restore"] != null) restore = (bool)args["restore"];
            if (args["list"] != null) list = (bool)args["list"];
            if (args["skirt"] != null) skirt = (float)args["skirt"];
            if (args["drop"] != null) drop = (float)args["drop"];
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

        StringBuilder sb = new StringBuilder();

        int xBase = Mathf.Max(0, Mathf.FloorToInt((Xmin - skirt - tp.x) / stepX) - 1);
        int yBase = Mathf.Max(0, Mathf.FloorToInt((Zmin - skirt - tp.z) / stepZ) - 1);
        int xEnd  = Mathf.Min(res - 1, Mathf.CeilToInt((Xmax + skirt - tp.x) / stepX) + 1);
        int yEnd  = Mathf.Min(res - 1, Mathf.CeilToInt((Zmax + skirt - tp.z) / stepZ) + 1);
        int w = xEnd - xBase + 1;
        int h = yEnd - yBase + 1;

        if (restore)
        {
            if (!File.Exists(BackupPath)) return "ERROR: backup not found: " + BackupPath;
            string[] lines = File.ReadAllLines(BackupPath);
            int first = 0;
            while (first < lines.Length && lines[first].StartsWith("#")) first++;
            float[,] bak = new float[h, w];
            for (int yi = 0; yi < h; yi++)
            {
                string[] parts = lines[first + yi].Split(',');
                for (int xi = 0; xi < w; xi++) bak[yi, xi] = float.Parse(parts[xi], System.Globalization.CultureInfo.InvariantCulture);
            }
            td.SetHeights(xBase, yBase, bak);
            T.Flush(); EditorUtility.SetDirty(td); EditorSceneManager.MarkSceneDirty(isl.scene);
            return "RESTORED heightmap window (" + xBase + "," + yBase + ") " + w + "x" + h;
        }

        Renderer[] all = group.GetComponentsInChildren<Renderer>(true);
        List<Renderer> slabs = new List<Renderer>();
        Renderer seal = null;
        for (int i = 0; i < all.Length; i++)
        {
            if (all[i].transform.name.StartsWith("Courtyard paving")) slabs.Add(all[i]);
            else if (all[i].transform.name.StartsWith("Weathered sun seal")) seal = all[i];
        }

        double a, b, c;
        FitPlane(slabs, out a, out b, out c);

        sb.AppendLine((apply ? "APPLY" : "DRY RUN") + "  skirt=" + skirt.ToString("F1") + " drop=" + drop.ToString("F2"));
        sb.AppendLine("plane(top surface) = " + a.ToString("F4") + " + " + b.ToString("F5") + "*(x-" + X0 + ") + " + c.ToString("F5") + "*(z-" + Z0 + ")   (" + slabs.Count + " stones)");

        // ---------- terrain ----------
        float[,] heights = td.GetHeights(xBase, yBase, w, h);
        float minDelta = 0f, maxDelta = 0f, sumAbs = 0f;
        int changed = 0;
        float[,] outH = new float[h, w];
        for (int yi = 0; yi < h; yi++)
        {
            float wz = tp.z + (yBase + yi) * stepZ;
            for (int xi = 0; xi < w; xi++)
            {
                float wx = tp.x + (xBase + xi) * stepX;
                float orig = tp.y + heights[yi, xi] * size.y;
                double target = Plane(wx, wz, a, b, c) - drop;
                float wgt = 1f - Smooth(OutsideDistance(wx, wz) / skirt);
                float final = Mathf.Lerp(orig, (float)target, wgt);
                outH[yi, xi] = (final - tp.y) / size.y;
                float d = final - orig;
                if (Mathf.Abs(d) > 0.01f) changed++;
                if (d < minDelta) minDelta = d;
                if (d > maxDelta) maxDelta = d;
                sumAbs += Mathf.Abs(d);
            }
        }
        sb.AppendLine("terrain pixels changed=" + changed + "/" + (w * h)
            + "  delta min=" + minDelta.ToString("F2") + " max=" + maxDelta.ToString("F2")
            + " meanAbs=" + (sumAbs / (w * h)).ToString("F2"));
        if (apply) { td.SetHeights(xBase, yBase, outH); T.Flush(); EditorUtility.SetDirty(td); }

        // ---------- stones: seat the top surface on the plane ----------
        int moved = 0; float worst = 0f;
        for (int i = 0; i < slabs.Count; i++)
        {
            float ar;
            float top = MeanTopY(slabs[i], out ar);
            Bounds bd = slabs[i].bounds;
            float want = (float)Plane(bd.center.x, bd.center.z, a, b, c);
            float shift = want - top;
            if (list) sb.AppendLine("   " + slabs[i].transform.name.PadRight(22) + " top=" + top.ToString("F2") + " plane=" + want.ToString("F2") + " shift=" + shift.ToString("F2"));
            if (Mathf.Abs(shift) > 0.005f)
            {
                if (apply)
                {
                    Undo.RecordObject(slabs[i].transform, "Seat courtyard stone");
                    Vector3 p = slabs[i].transform.position; p.y += shift; slabs[i].transform.position = p;
                }
                moved++;
                if (Mathf.Abs(shift) > worst) worst = Mathf.Abs(shift);
            }
        }
        sb.AppendLine("stones seated=" + moved + "/" + slabs.Count + " maxShift=" + worst.ToString("F2"));

        // ---------- sun seal ----------
        if (seal == null) sb.AppendLine("sun seal: NOT FOUND");
        else
        {
            float ar;
            float top = MeanTopY(seal, out ar);
            Bounds bd = seal.bounds;
            double planeAtSeal = Plane(bd.center.x, bd.center.z, a, b, c);
            float shift = (float)planeAtSeal + SealProud - top;
            if (apply && Mathf.Abs(shift) > 0.005f)
            {
                Undo.RecordObject(seal.transform, "Seat sun seal");
                Vector3 p = seal.transform.position; p.y += shift; seal.transform.position = p;
            }
            sb.AppendLine("sun seal: top=" + top.ToString("F2") + " plane=" + planeAtSeal.ToString("F2")
                + " topArea=" + ar.ToString("F0") + " shift=" + shift.ToString("F2") + " => sits " + SealProud.ToString("F2") + " above paving");
        }

        if (apply) { EditorSceneManager.MarkSceneDirty(isl.scene); sb.AppendLine("scene + terrain marked dirty"); }
        return sb.ToString();
    }
}
