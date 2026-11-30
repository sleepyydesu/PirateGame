using System;
using UnityEngine;
using UnityEditor;
using Newtonsoft.Json.Linq;

// Points the Scene View at a location so the result can be screenshotted.
public static class FrameView
{
    public static string Execute(JObject args)
    {
        float px = 2175f, py = 11.8f, pz = 999f, size = 30f, pitch = 35f, yaw = 200f;
        if (args != null)
        {
            if (args["px"] != null) px = (float)args["px"];
            if (args["py"] != null) py = (float)args["py"];
            if (args["pz"] != null) pz = (float)args["pz"];
            if (args["size"] != null) size = (float)args["size"];
            if (args["pitch"] != null) pitch = (float)args["pitch"];
            if (args["yaw"] != null) yaw = (float)args["yaw"];
        }
        SceneView sv = SceneView.lastActiveSceneView;
        if (sv == null) return "ERROR: no scene view.";
        sv.pivot = new Vector3(px, py, pz);
        sv.size = size;
        sv.rotation = Quaternion.Euler(pitch, yaw, 0f);
        sv.Repaint();
        return "framed pivot=(" + px + "," + py + "," + pz + ") size=" + size + " rot=(" + pitch + "," + yaw + ")";
    }
}
