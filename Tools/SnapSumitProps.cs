using System;
using System.Text;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Newtonsoft.Json.Linq;

public static class SnapSumitProps
{
    static readonly string[] Groups = new string[]
    {
        "Bridge terrain - rocks and woodland (2)",
        "Pond - shoreline and woodland (2)",
        "Ocean - coastal rocks and planting (4)",
        "Ocean - coastal rocks and planting (5)",
        "Ocean - coastal rocks and planting (6)",
        "Harbor shoreline and water (2)"
    };

    // Anything whose name contains one of these is left alone (water surfaces, lilies).
    static readonly string[] SkipNames = new string[] { "water", "Water", "WaterLily", "tidal" };

    const float ContainerSpread = 12f; // > this XZ span => grouping node, not a single prop

    static float GroundY(Vector3 p, Terrain[] terrs)
    {
        float best = float.NaN;
        float bestDist = float.MaxValue;
        for (int i = 0; i < terrs.Length; i++)
        {
            Vector3 tp = terrs[i].transform.position;
            Vector3 sz = terrs[i].terrainData.size;
            float cx = Mathf.Clamp(p.x, tp.x, tp.x + sz.x);
            float cz = Mathf.Clamp(p.z, tp.z, tp.z + sz.z);
            float dx = p.x - cx;
            float dz = p.z - cz;
            float d = dx * dx + dz * dz;
            if (d < bestDist)
            {
                bestDist = d;
                best = terrs[i].SampleHeight(new Vector3(cx, 0f, cz)) + tp.y;
            }
        }
        return best;
    }

    static bool IsSkipped(string name)
    {
        for (int i = 0; i < SkipNames.Length; i++)
            if (name.IndexOf(SkipNames[i], StringComparison.Ordinal) >= 0) return true;
        return false;
    }

    // Collects prop roots under a group. A node is a container (recursed into) when its
    // renderers span more than ContainerSpread in X or Z; otherwise it is one prop.
    static void Collect(Transform node, Terrain[] terrs, List<Transform> props, int depth)
    {
        if (depth > 6) return;
        Renderer[] all = node.GetComponentsInChildren<Renderer>(true);
        if (all.Length == 0) return;
        Bounds b = all[0].bounds;
        for (int i = 1; i < all.Length; i++) b.Encapsulate(all[i].bounds);
        bool container = node.childCount > 0 && (b.size.x > ContainerSpread || b.size.z > ContainerSpread);
        if (container)
        {
            for (int i = 0; i < node.childCount; i++) Collect(node.GetChild(i), terrs, props, depth + 1);
            return;
        }
        props.Add(node);
    }

    static float MeanGap(Transform prop, Terrain[] terrs, out int samples, out int floatingBefore, float floatThreshold)
    {
        Renderer[] rs = prop.GetComponentsInChildren<Renderer>(true);
        float sum = 0f;
        samples = 0;
        floatingBefore = 0;
        for (int i = 0; i < rs.Length; i++)
        {
            if (rs[i] is ParticleSystemRenderer) continue;
            Bounds b = rs[i].bounds;
            float gy = GroundY(b.center, terrs);
            if (float.IsNaN(gy)) continue;
            float gap = b.min.y - gy;
            if (gap > floatThreshold) floatingBefore++;
            sum += gap;
            samples++;
        }
        if (samples == 0) return 0f;
        return sum / samples;
    }

    public static string Execute(JObject args)
    {
        bool apply = false;
        float tolerance = 0.25f;
        float floatThreshold = 0.5f;
        if (args != null)
        {
            if (args["apply"] != null) apply = (bool)args["apply"];
            if (args["tolerance"] != null) tolerance = (float)args["tolerance"];
            if (args["floatThreshold"] != null) floatThreshold = (float)args["floatThreshold"];
        }

        GameObject isl = GameObject.Find("Island1");
        if (isl == null) return "ERROR: Island1 root GameObject not found.";

        Terrain[] terrs = UnityEngine.Object.FindObjectsOfType<Terrain>();
        StringBuilder sb = new StringBuilder();
        sb.AppendLine((apply ? "APPLY" : "DRY RUN") + "  tolerance=" + tolerance.ToString("F2") + " floatThreshold=" + floatThreshold.ToString("F2"));

        int totalProps = 0, totalMoved = 0, totalOk = 0, totalSkip = 0, totalNoSample = 0;
        int renderersBefore = 0, renderersAfter = 0, totalRenderers = 0;
        float maxMove = 0f;

        if (apply) Undo.SetCurrentGroupName("Snap Sumit 1 props to terrain");
        int undoGroup = apply ? Undo.GetCurrentGroup() : 0;

        for (int g = 0; g < Groups.Length; g++)
        {
            Transform grp = null;
            for (int i = 0; i < isl.transform.childCount; i++)
                if (isl.transform.GetChild(i).name == Groups[g]) { grp = isl.transform.GetChild(i); break; }

            if (grp == null) { sb.AppendLine(Groups[g] + ": NOT FOUND"); continue; }

            List<Transform> props = new List<Transform>();
            for (int i = 0; i < grp.childCount; i++) Collect(grp.GetChild(i), terrs, props, 0);

            int moved = 0, ok = 0, skip = 0, noSample = 0;
            int rBefore = 0, rTotal = 0;
            float gMax = 0f;

            for (int i = 0; i < props.Count; i++)
            {
                Transform p = props[i];
                if (IsSkipped(p.name)) { skip++; continue; }

                int samples, floatB;
                float mean = MeanGap(p, terrs, out samples, out floatB, floatThreshold);
                if (samples == 0) { noSample++; continue; }

                rBefore += floatB;
                rTotal += samples;

                if (Mathf.Abs(mean) <= tolerance) { ok++; continue; }

                if (apply)
                {
                    Renderer[] rs = p.GetComponentsInChildren<Renderer>(true);
                    for (int k = 0; k < rs.Length; k++) Undo.RecordObject(rs[k].transform, "Snap prop to terrain");
                    Undo.RecordObject(p, "Snap prop to terrain");
                    Vector3 np = p.position;
                    np.y -= mean;
                    p.position = np;
                }

                moved++;
                if (Mathf.Abs(mean) > gMax) gMax = Mathf.Abs(mean);
                if (Mathf.Abs(mean) > maxMove) maxMove = Mathf.Abs(mean);
            }

            sb.AppendLine(Groups[g] + ": props=" + props.Count + " moved=" + moved + " alreadyOK=" + ok + " skipped=" + skip + " noSample=" + noSample
                + " | floatingRenderersBefore=" + rBefore + "/" + rTotal + " | maxShift=" + gMax.ToString("F2"));

            totalProps += props.Count; totalMoved += moved; totalOk += ok; totalSkip += skip; totalNoSample += noSample;
            renderersBefore += rBefore; totalRenderers += rTotal;
        }

        if (apply) Undo.CollapseUndoOperations(undoGroup);

        if (apply)
        {
            EditorSceneManager.MarkSceneDirty(isl.scene);
            sb.AppendLine("scene marked dirty (call save_scene to persist)");
        }

        sb.AppendLine("TOTAL props=" + totalProps + " moved=" + totalMoved + " alreadyOK=" + totalOk + " skipped=" + totalSkip + " noSample=" + totalNoSample);
        sb.AppendLine("TOTAL floating renderers (>|" + floatThreshold.ToString("F2") + "|) before=" + renderersBefore + " of " + totalRenderers);
        sb.AppendLine("maxShift=" + maxMove.ToString("F2"));
        return sb.ToString();
    }
}
