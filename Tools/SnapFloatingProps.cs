using System;
using System.Text;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Newtonsoft.Json.Linq;

// Drops props that are genuinely floating (nothing underneath them) onto the first
// surface below. Props resting on their own footing, a ledge, a rock or a wall are
// left untouched, because a downward ray from their underside hits that support at ~0.
public static class SnapFloatingProps
{
    static readonly string[] Groups = new string[]
    {
        "04 - Processional paving (2)",
        "06 - Ruined courts (2)",
        "07 - Fallen masonry and bedrock (2)",
        "08 - Cloister planting (2)",
        "09 - Offerings and remains (2)",
        "11 - Terrain-fitted foundations (2)"
    };

    const float ContainerSpread = 14f;  // > this XZ span => grouping node, recurse
    const float ProbeLift = 0.05f;      // start the probe this far above the underside
    const float FloatThreshold = 0.30f; // first surface closer than this => supported

    static bool IsContainer(Transform node)
    {
        if (node.childCount == 0) return false;
        Renderer[] all = node.GetComponentsInChildren<Renderer>(true);
        if (all.Length == 0) return false;
        Bounds b = all[0].bounds;
        for (int i = 1; i < all.Length; i++) b.Encapsulate(all[i].bounds);
        return b.size.x > ContainerSpread || b.size.z > ContainerSpread;
    }

    static void Collect(Transform node, List<Transform> props, int depth)
    {
        if (depth > 6) return;
        if (node.GetComponentsInChildren<Renderer>(true).Length == 0) return;
        if (IsContainer(node))
        {
            for (int i = 0; i < node.childCount; i++) Collect(node.GetChild(i), props, depth + 1);
            return;
        }
        props.Add(node);
    }

    // Distance from the prop's underside down to the first surface that is not the prop itself.
    // Returns -1 when nothing was found below.
    static float DropDistance(Transform prop, Bounds b)
    {
        Vector3 origin = new Vector3(b.center.x, b.min.y + ProbeLift, b.center.z);
        RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore);
        if (hits.Length == 0) return -1f;
        float best = float.MaxValue;
        for (int i = 0; i < hits.Length; i++)
        {
            if (hits[i].collider == null) continue;
            if (hits[i].collider.transform.IsChildOf(prop)) continue;
            if (hits[i].distance < best) best = hits[i].distance;
        }
        return best == float.MaxValue ? -1f : best;
    }

    public static string Execute(JObject args)
    {
        bool apply = false;
        float floatThreshold = FloatThreshold;
        bool listAll = false;
        if (args != null)
        {
            if (args["apply"] != null) apply = (bool)args["apply"];
            if (args["floatThreshold"] != null) floatThreshold = (float)args["floatThreshold"];
            if (args["list"] != null) listAll = (bool)args["list"];
        }

        GameObject isl = GameObject.Find("Island1");
        if (isl == null) return "ERROR: Island1 root not found.";

        StringBuilder sb = new StringBuilder();
        sb.AppendLine((apply ? "APPLY" : "DRY RUN") + "  floatThreshold=" + floatThreshold.ToString("F2"));

        if (apply) Undo.SetCurrentGroupName("Snap floating props to ground");
        int undoGroup = apply ? Undo.GetCurrentGroup() : 0;

        int grandMoved = 0, grandFloat = 0, grandSup = 0, grandNoProbe = 0;
        float grandMax = 0f;

        for (int g = 0; g < Groups.Length; g++)
        {
            Transform grp = null;
            for (int i = 0; i < isl.transform.childCount; i++)
                if (isl.transform.GetChild(i).name == Groups[g]) { grp = isl.transform.GetChild(i); break; }
            if (grp == null) { sb.AppendLine(Groups[g] + ": NOT FOUND"); continue; }

            List<Transform> props = new List<Transform>();
            for (int i = 0; i < grp.childCount; i++) Collect(grp.GetChild(i), props, 0);

            int moved = 0, supported = 0, noProbe = 0;
            float gMax = 0f;
            List<string> worst = new List<string>();

            for (int i = 0; i < props.Count; i++)
            {
                Transform p = props[i];
                Renderer[] rs = p.GetComponentsInChildren<Renderer>(true);
                if (rs.Length == 0) continue;
                Bounds b = rs[0].bounds;
                for (int k = 1; k < rs.Length; k++) b.Encapsulate(rs[k].bounds);

                float d = DropDistance(p, b);
                if (d < 0f) { noProbe++; continue; }
                if (d <= floatThreshold) { supported++; continue; }

                float shift = d - ProbeLift;
                if (apply)
                {
                    for (int k = 0; k < rs.Length; k++) Undo.RecordObject(rs[k].transform, "Snap prop");
                    Undo.RecordObject(p, "Snap prop");
                    Vector3 np = p.position;
                    np.y -= shift;
                    p.position = np;
                }
                moved++;
                if (shift > gMax) gMax = shift;
                if (shift > grandMax) grandMax = shift;
                worst.Add(shift.ToString("F2") + "  " + p.name);
            }

            sb.AppendLine(Groups[g] + ": props=" + props.Count + " floatingMoved=" + moved + " supported=" + supported + " noProbe=" + noProbe
                + " maxShift=" + gMax.ToString("F2"));

            if (moved > 0)
            {
                worst.Sort();
                worst.Reverse();
                int show = listAll ? worst.Count : Mathf.Min(6, worst.Count);
                for (int i = 0; i < show; i++) sb.AppendLine("      " + worst[i]);
            }

            grandMoved += moved; grandFloat += moved; grandSup += supported; grandNoProbe += noProbe;
        }

        if (apply) Undo.CollapseUndoOperations(undoGroup);
        if (apply) EditorSceneManager.MarkSceneDirty(isl.scene);

        sb.AppendLine("TOTAL floatingMoved=" + grandMoved + " supported=" + grandSup + " noProbe=" + grandNoProbe + " maxShift=" + grandMax.ToString("F2"));
        return sb.ToString();
    }
}
