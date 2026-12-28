/*
 ISC License

 Copyright (c) 2025, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

 Permission to use, copy, modify, and/or distribute this software for any
 purpose with or without fee is hereby granted, provided that the above
 copyright notice and this permission notice appear in all copies.

 THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
 WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
 MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
 ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
 WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
 ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
 OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

 */

using UnityEngine;

/// <summary>
/// Enables calculation of depth texture for attached camera
/// </summary>
public class EnableDepthLayer : MonoBehaviour
{
    [SerializeField] private Material postProcessMaterial;

    public RenderTexture camOutput;
    public void OnEnable()
    {
        // The shared no-display camera adds this effect at runtime.
        if (!postProcessMaterial) postProcessMaterial = Resources.Load<Material>("Materials/DepthMapMat");
        Camera cam = GetComponent<Camera>();
        cam.depthTextureMode = cam.depthTextureMode | DepthTextureMode.Depth;
    }

    private readonly InstrumentSceneProjection projection = new InstrumentSceneProjection();

    private void OnPreCull() => projection.Apply(transform, depth: true);
    private void OnPostRender() => projection.RestoreDisplay();
    private void OnDisable() => projection.RestoreDisplay();

    void OnRenderImage(RenderTexture source, RenderTexture destination)
    {
        camOutput = source;
        Graphics.Blit(source, destination, postProcessMaterial);
    }
}
