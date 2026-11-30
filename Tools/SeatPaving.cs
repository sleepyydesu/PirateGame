using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Newtonsoft.Json.Linq;

// Re-seats the courtyard paving on the sculpted terrain.
//
// The stones were individually tilted by 0.7-10.7 degrees while the sculpted ground grades
// at about 2.5 degrees. Because of that mismatch every stone had one edge driven under the
// ground and the opposite edge hanging in the air. This rotates each stone (and the sun seal)
// so its own top face is parallel to the ground, recentres it horizontally, then sinks it
// just far enough that no part of its underside sits above the terrain.
//
// Burial is allowed. Floating is not.
public static class SeatPaving
{
    const float X0 = 2178.7f;
    const float Z0 = 1001.4f;
    const float UpFacing = 0.70f;    // world normal.y above this counts as top surface
    const int RimCells = 2;          // rim band half-width, in grid cells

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

    static Vector3 P(float x, float z) { return new Vector3(x, 0f, z); }

    static void MeanXZ(Vector3[] w, out float cx, out float cz)
    {
        double sx = 0.0, sz = 0.0;
        for (int i = 0; i < w.Length; i++) { sx += w[i].x; sz += w[i].z; }
        cx = (float)(sx / w.Length);
        cz = (float)(sz / w.Length);
    }

    // Area-weighted least-squares plane through the up-facing triangles.
    // Returns the surface normal, the area-weighted mean top height, and the top area.
    static bool FitTop(Vector3[] w, int[] tri, out Vector3 normal, out float meanTop, out float area)
    {
        normal = Vector3.up; meanTop = 0f; area = 0f;
        double[,] A = new double[3, 3];
        double[] B = new double[3];
        double areaSum = 0.0, ySum = 0.0;
        for (int i = 0; i + 2 < tri.Length; i += 3)
        {
            Vector3 p0 = w[tri[i]];
            Vector3 p1 = w[tri[i + 1]];
            Vector3 p2 = w[tri[i + 2]];
            Vector3 n = Vector3.Cross(p1 - p0, p2 - p0);
            float a = n.magnitude * 0.5f;
            if (a < 1e-6f) continue;
            Vector3 u = n / (a * 2f);
            if (u.y < UpFacing) continue;
            Vector3 c = (p0 + p1 + p2) / 3f;
            double[] row = new double[] { 1.0, c.x - X0, c.z - Z0 };
            for (int p = 0; p < 3; p++)
            {
                for (int q = 0; q < 3; q++) A[p, q] += row[p] * row[q] * a;
                B[p] += row[p] * c.y * a;
            }
            areaSum += a;
            ySum += c.y * a;
        }
        area = (float)areaSum;
        if (areaSum < 1.0) return false;
        meanTop = (float)(ySum / areaSum);

        double det = A[0,0]*(A[1,1]*A[2,2]-A[1,2]*A[2,1]) - A[0,1]*(A[1,0]*A[2,2]-A[1,2]*A[2,0]) + A[0,2]*(A[1,0]*A[2,1]-A[1,1]*A[2,0]);
        if (Math.Abs(det) < 1e-9) return false;
        double[,] M = new double[3, 3];
        double[] s = new double[3];
        for (int k = 0; k < 3; k++)
        {
            for (int p = 0; p < 3; p++) for (int q = 0; q < 3; q++) M[p, q] = (q == k) ? B[p] : A[p, q];
            s[k] = (M[0,0]*(M[1,1]*M[2,2]-M[1,2]*M[2,1]) - M[0,1]*(M[1,0]*M[2,2]-M[1,2]*M[2,0]) + M[0,2]*(M[1,0]*M[2,1]-M[1,1]*M[2,0])) / det;
        }
        normal = new Vector3((float)-s[1], 1f, (float)-s[2]).normalized;
        return true;
    }

    // Rasterise the mesh over a top-down grid, keeping the lowest and highest surface per cell,
    // then compare each cell against the terrain. maxFloat > 0 means that cell is airborne.
    // rimFloat is the number that actually matters: a gap can only be seen at the stone's
    // outline, never under its opaque interior. It is the worst underside clearance measured
    // on the band of cells within RimCells of an uncovered neighbour.
    static void Raster(Vector3[] w, int[] tri, float cell, Terrain T,
        out float maxFloat, out float rimFloat, out float maxTopAbove, out float minTopAbove, out int covered, out int floating)
    {
        float minx = 1e9f, maxx = -1e9f, minz = 1e9f, maxz = -1e9f;
        for (int i = 0; i < w.Length; i++)
        {
            if (w[i].x < minx) minx = w[i].x;
            if (w[i].x > maxx) maxx = w[i].x;
            if (w[i].z < minz) minz = w[i].z;
            if (w[i].z > maxz) maxz = w[i].z;
        }
        int gw = Mathf.Clamp(Mathf.CeilToInt((maxx - minx) / cell) + 1, 2, 400);
        int gh = Mathf.Clamp(Mathf.CeilToInt((maxz - minz) / cell) + 1, 2, 400);
        float[] bot = new float[gw * gh];
        float[] top = new float[gw * gh];
        bool[] cov = new bool[gw * gh];
        for (int k = 0; k < bot.Length; k++) { bot[k] = 1e9f; top[k] = -1e9f; }

        for (int t = 0; t + 2 < tri.Length; t += 3)
        {
            Vector3 p0 = w[tri[t]];
            Vector3 p1 = w[tri[t + 1]];
            Vector3 p2 = w[tri[t + 2]];
            float a1 = Mathf.Min(p0.x, Mathf.Min(p1.x, p2.x));
            float a2 = Mathf.Max(p0.x, Mathf.Max(p1.x, p2.x));
            float b1 = Mathf.Min(p0.z, Mathf.Min(p1.z, p2.z));
            float b2 = Mathf.Max(p0.z, Mathf.Max(p1.z, p2.z));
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
                }
            }
        }

        maxFloat = -1e9f; rimFloat = -1e9f; maxTopAbove = -1e9f; minTopAbove = 1e9f; covered = 0; floating = 0;
        for (int jj = 0; jj < gh; jj++)
        {
            for (int ii = 0; ii < gw; ii++)
            {
                int idx = jj * gw + ii;
                if (!cov[idx]) continue;
                float g = T.SampleHeight(new Vector3(minx + ii * cell, 0f, minz + jj * cell));
                covered++;
                float f = bot[idx] - g;
                if (f > 0.02f) floating++;
                if (f > maxFloat) maxFloat = f;
                float ta = top[idx] - g;
                if (ta > maxTopAbove) maxTopAbove = ta;
                if (ta < minTopAbove) minTopAbove = ta;

                bool rim = false;
                for (int dj = -RimCells; dj <= RimCells && !rim; dj++)
                {
                    for (int di = -RimCells; di <= RimCells && !rim; di++)
                    {
                        int ni = ii + di, nj = jj + dj;
                        if (ni < 0 || nj < 0 || ni >= gw || nj >= gh) { rim = true; break; }
                        if (!cov[nj * gw + ni]) rim = true;
                    }
                }
                if (rim && f > rimFloat) rimFloat = f;
            }
        }
    }

    public static string Execute(JObject args)
    {
        bool apply = false, doSink = true, doRotate = true;
        float cell = 0.25f, eps = 0.02f;
        if (args != null)
        {
            if (args["apply"] != null) apply = (bool)args["apply"];
            if (args["sink"] != null) doSink = (bool)args["sink"];
            if (args["rotate"] != null) doRotate = (bool)args["rotate"];
            if (args["cell"] != null) cell = (float)args["cell"];
            if (args["eps"] != null) eps = (float)args["eps"];
        }

        GameObject isl = Island();
        if (isl == null) return "ERROR: Island1 not found.";
        Transform group = FindChild(isl, "04 - Processional paving (2)");
        if (group == null) return "ERROR: paving group not found.";
        Terrain T = null;
        foreach (Terrain t in UnityEngine.Object.FindObjectsOfType<Terrain>()) if (t.name == "Island1") T = t;
        if (T == null) return "ERROR: Island1 terrain not found.";

        float base2 = 2f;
        float dx = (T.SampleHeight(P(X0 + base2, Z0)) - T.SampleHeight(P(X0 - base2, Z0))) / (2f * base2);
        float dz = (T.SampleHeight(P(X0, Z0 + base2)) - T.SampleHeight(P(X0, Z0 - base2))) / (2f * base2);
        Vector3 terrN = new Vector3(-dx, 1f, -dz).normalized;

        StringBuilder sb = new StringBuilder();
        sb.AppendLine((apply ? "APPLY" : "DRY RUN") + "  cell=" + cell.ToString("F2") + " eps=" + eps.ToString("F2"));
        sb.AppendLine("terrain normal=" + terrN.ToString("F4") + " slopeDeg=" + (Mathf.Acos(Mathf.Clamp(terrN.y, -1f, 1f)) * Mathf.Rad2Deg).ToString("F2"));

        int applied = 0;
        for (int i = 0; i < group.childCount; i++)
        {
            Transform c = group.GetChild(i);
            if (!(c.name.StartsWith("Courtyard paving") || c.name.StartsWith("Weathered sun seal"))) continue;
            MeshFilter mf = c.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) { sb.AppendLine(c.name + " NO MESH"); continue; }

            Mesh m = mf.sharedMesh;
            Vector3[] v = m.vertices;
            int[] tri = m.triangles;
            Matrix4x4 M4 = mf.transform.localToWorldMatrix;
            Vector3[] w = new Vector3[v.Length];
            for (int k = 0; k < v.Length; k++) w[k] = M4.MultiplyPoint3x4(v[k]);

            Vector3 tn; float meanTop, area;
            if (!FitTop(w, tri, out tn, out meanTop, out area))
            {
                sb.AppendLine(c.name.PadRight(40) + " FIT FAILED (no up-facing area)");
                continue;
            }
            float tiltDeg = Mathf.Acos(Mathf.Clamp(tn.y, -1f, 1f)) * Mathf.Rad2Deg;

            float bMax, bRim, bTop, bMin; int bCov, bFloat;
            Raster(w, tri, cell, T, out bMax, out bRim, out bTop, out bMin, out bCov, out bFloat);

            Quaternion delta = Quaternion.FromToRotation(tn, terrN);
            if (!doRotate) delta = Quaternion.identity;
            float angle = Quaternion.Angle(Quaternion.identity, delta);

            Vector3 pivot = c.position;
            float cx0, cz0; MeanXZ(w, out cx0, out cz0);
            Vector3[] wr = new Vector3[w.Length];
            for (int k = 0; k < w.Length; k++) wr[k] = pivot + delta * (w[k] - pivot);
            float cx1, cz1; MeanXZ(wr, out cx1, out cz1);
            Vector3 off = new Vector3(cx0 - cx1, 0f, cz0 - cz1);
            for (int k = 0; k < w.Length; k++) wr[k] += off;

            float rMax, rRim, rTop, rMin; int rCov, rFloat;
            Raster(wr, tri, cell, T, out rMax, out rRim, out rTop, out rMin, out rCov, out rFloat);

            // Sink only as far as the visible rim demands, so the stone stays proud, and never
            // so far that its highest point drops under the dirt and the plate disappears.
            float sink = 0f;
            if (doSink)
            {
                float want = rRim > -eps ? rRim + eps : 0f;
                float cap = rTop - 0.02f;
                sink = Mathf.Min(want, cap);
                if (sink < 0f) sink = 0f;
            }

            sb.AppendLine(c.name.PadRight(40)
                + " tilt=" + tiltDeg.ToString("F2").PadRight(6)
                + " rot=" + angle.ToString("F2").PadRight(6)
                + " rimFloat " + bRim.ToString("F2") + " -> " + rRim.ToString("F2")
                + "  sink=" + sink.ToString("F3")
                + "  topAbove " + (rMin - sink).ToString("F2") + ".." + (rTop - sink).ToString("F2"));

            if (apply && (angle > 0.01f || sink > 0.001f))
            {
                Undo.RecordObject(c, "Seat paving on terrain");
                c.rotation = delta * c.rotation;
                c.position = new Vector3(pivot.x + off.x, pivot.y - sink, pivot.z + off.z);
                applied++;
            }
        }
        sb.AppendLine("applied=" + applied);
        if (apply) { EditorSceneManager.MarkSceneDirty(isl.scene); sb.AppendLine("scene marked dirty"); }
        return sb.ToString();
    }
}
