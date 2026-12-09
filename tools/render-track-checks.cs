// Renders the two frames the track's look is judged by, for tools/check-track-look.ps1:
//   * the scene's own TopDownCamera (the user's camera in 20_Race.unity),
//   * a fixed probe over a bank panel that is provably inside the frame.
// Evaluated by the Unity Editor through `unity command script eval --file`.
UnityEngine.Camera top = null;
foreach (var c in UnityEngine.Object.FindObjectsByType<UnityEngine.Camera>(UnityEngine.FindObjectsSortMode.None))
    if (c.name.IndexOf("TopDown", System.StringComparison.OrdinalIgnoreCase) >= 0) top = c;

const int width = 960, height = 600;
System.Action<UnityEngine.Camera, string> shot = (camera, path) => {
    var target = new UnityEngine.RenderTexture(width, height, 24);
    var previous = camera.targetTexture;
    camera.targetTexture = target;
    camera.Render();
    UnityEngine.RenderTexture.active = target;
    var tex = new UnityEngine.Texture2D(width, height, UnityEngine.TextureFormat.RGB24, false);
    tex.ReadPixels(new UnityEngine.Rect(0, 0, width, height), 0, 0);
    tex.Apply();
    UnityEngine.RenderTexture.active = null;
    camera.targetTexture = previous;
    UnityEngine.Object.Destroy(target);
    System.IO.File.WriteAllBytes(path, UnityEngine.ImageConversion.EncodeToPNG(tex));
    UnityEngine.Object.Destroy(tex);
};

string folder = @"E:\Meine Programme\Unity\Projects\slipstream\build32\";
if (top != null) shot(top, folder + "topdown.png");

var probe = new UnityEngine.GameObject("TrackLookProbe");
probe.transform.position = new UnityEngine.Vector3(56f, 34f, 93f);
probe.transform.rotation = UnityEngine.Quaternion.Euler(90f, 0f, 0f);
var probeCamera = probe.AddComponent<UnityEngine.Camera>();
probeCamera.clearFlags = UnityEngine.CameraClearFlags.Skybox;
probeCamera.fieldOfView = 40f;
probeCamera.nearClipPlane = 0.3f;
probeCamera.farClipPlane = 500f;
shot(probeCamera, folder + "bankshot.png");
UnityEngine.Object.DestroyImmediate(probe);

UnityEngine.Debug.Log("TRACKLOOK: rendered (topDown camera " + (top != null ? "found" : "missing") + ")");
