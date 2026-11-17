using System;
using System.Text;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Newtonsoft.Json.Linq;

// Seats named paving slabs so their walking surface sits just proud of the terrain.
// Uses the area-weighted mean of the up-facing triangles, because these weathered
// stones have bounding-box peaks 0.3-0.7 m above their actual top surface.
public static class SeatSlabOnGround
{
    const float UpFacing = 0.70f;

    static float MeanTopY(Renderer r, out bool ok)
    {
        ok = false;
        MeshFilter mf = r.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return r.bounds.max.y;
        Mesh m = mf.sharedMesh;
        Vector3[] v = m.vertices;
        int[] tri = m.triangles;
        Transform tr = r.transform;
        float aS = 0f, yS = 0f;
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
            yS += ((p0.y + p1.y + p2.y) / 3f) * a;
            aS += a;
        }
        if (aS < 1e-5f) return r.bounds.max.y;
        ok = true;
        return yS / aS;
    }

    public static string Execute(JObject args)
    {
        bool apply = false;
        float proud = 0.06f;
        string names = "";
        if (args != null)
        {
            if (args["apply"] != null) apply = (bool)args["apply"];
            if (args["proud"] != null) proud = (float)args["proud"];
            if (args["names"] != null) names = (string)args["names"];
        }
        if (string.IsNullOrEmpty(names)) return "ERROR: names is required.";

        GameObject isl = GameObject.Find("Island1");
        if (isl == null) return "ERROR: Island1 not found.";
        Transform g = null;
        for (int i = 0; i < isl.transform.childCount; i++)
            if (isl.transform.GetChild(i).name == "04 - Processional paving (2)") g = isl.transform.GetChild(i);
        if (g == null) return "ERROR: paving group not found.";

        Terrain T = null;
        foreach (Terrain t in UnityEngine.Object.FindObjectsOfType<Terrain>()) if (t.name == "Island1") T = t;

        List<string> want = new List<string>();
        string[] raw = names.Split(',');
        for (int i = 0; i < raw.Length; i++) want.Add(raw[i].Trim());

        StringBuilder sb = new StringBuilder();
        sb.AppendLine((apply ? "APPLY" : "DRY RUN") + " proud=" + proud.ToString("F2"));

        Renderer[] rs = g.GetComponentsInChildren<Renderer>(true);
        int hits = 0;
        for (int i = 0; i < rs.Length; i++)
        {
            string nm = rs[i].transform.name;
            bool match = false;
            for (int k = 0; k < want.Count; k++) if (nm == want[k]) { match = true; break; }
            if (!match) continue;
            hits++;

            bool ok;
            float top = MeanTopY(rs[i], out ok);
            Bounds b = rs[i].bounds;
            float gnd = T.SampleHeight(new Vector3(b.center.x, 0f, b.center.z));
            float shift = gnd + proud - top;

            if (apply && Mathf.Abs(shift) > 0.005f)
            {
                Undo.RecordObject(rs[i].transform, "Seat paving slab");
                Vector3 p = rs[i].transform.position;
                p.y += shift;
                rs[i].transform.position = p;
            }
            sb.AppendLine(nm.PadRight(42) + " top=" + top.ToString("F2") + " gnd=" + gnd.ToString("F2")
                + " rel=" + (top - gnd).ToString("F2") + "  shift=" + shift.ToString("F2")
                + (apply ? "  -> rel now " + (top + shift - gnd).ToString("F2") : ""));
        }
        sb.AppendLine("matched " + hits + "/" + want.Count);

        if (apply) EditorSceneManager.MarkSceneDirty(isl.scene);
        return sb.ToString();
    }
}
