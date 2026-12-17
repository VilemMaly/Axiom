using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Vypne mlhu scény (Lighting > Fog), jen když kreslí kamera minimapy.
/// Kamera je vysoko nad mapou, takže by přes mlhu viděla jen jednu barvu.
/// Dej na objekt s kamerou minimapy.
/// </summary>
[RequireComponent(typeof(Camera))]
public class MinimapNoFog : MonoBehaviour
{
    private Camera minimapCamera;
    private bool fogWasOn;

    private void OnEnable()
    {
        minimapCamera = GetComponent<Camera>();
        // Mlha je společná pro celou scénu, proto ji vypínáme jen na chvíli kolem této kamery
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        RenderPipelineManager.endCameraRendering += OnEndCamera;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        RenderPipelineManager.endCameraRendering -= OnEndCamera;
    }

    private void OnBeginCamera(ScriptableRenderContext context, Camera camera)
    {
        if (camera != minimapCamera) return;
        fogWasOn = RenderSettings.fog;
        RenderSettings.fog = false;
    }

    private void OnEndCamera(ScriptableRenderContext context, Camera camera)
    {
        if (camera != minimapCamera) return;
        RenderSettings.fog = fogWasOn;
    }
}
