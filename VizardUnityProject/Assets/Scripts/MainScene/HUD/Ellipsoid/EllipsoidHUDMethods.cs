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
/// Sets up and updates an ellipsoid HUD element
/// </summary>
public class EllipsoidHUDMethods : MonoBehaviour
{
    public GameObject myEllipsoid;
    public GameObject myEllipsoidInner;
    private int eIndex;
    private int scIndex;
    private SpacecraftController mySC;
    private bool inSpriteMode;
    private readonly float alphaValue = 0.6f;
    private Renderer outerSurface;
    private Renderer innerSurface;
    private Material plainMaterial;
    private static Material gridMaterial;
    private static Material unlitMaterial;
    private bool unlit;
    private Color? lastColor;
    private static readonly int GridId = Shader.PropertyToID("_ShowGrid");
    private MaterialPropertyBlock tint;
    private bool showingGrid;
    private static readonly int ColorId = Shader.PropertyToID("_Color");

    public void InitializeEllipsoid(int ellipsoidIndex, GameObject parent, int spacecraftIndex, int useGrid,
        bool useUnlit = false)
    {
        eIndex = ellipsoidIndex;
        mySC = parent.GetComponent<SpacecraftController>();
        scIndex = spacecraftIndex;

        outerSurface = myEllipsoid.GetComponent<Renderer>();
        innerSurface = myEllipsoidInner.GetComponent<Renderer>();
        plainMaterial = outerSurface.sharedMaterial;
        tint = new MaterialPropertyBlock();
        SetAppearance(useGrid == 1, useUnlit, null);
        transform.parent = parent.transform;
    }

    private void SetAppearance(bool grid, bool flat, Color? color)
    {
        // Missing colors retain the most recent tint, including across sprite transitions.
        bool changed = flat != unlit || grid != showingGrid;
        bool newColor = color.HasValue && (!lastColor.HasValue || !color.Value.Equals(lastColor.Value));
        if (!changed && !newColor) return;
        if (changed)
        {
            if (flat && !unlitMaterial)
                unlitMaterial = Resources.Load<Material>("Materials/Spacecraft_HUD/EllipsoidMatUnlit");
            if (!flat && grid && !gridMaterial)
                gridMaterial = Resources.Load<Material>("Materials/Spacecraft_HUD/EllipsoidMatWithGrid");

            // The flat shader selects the visible face for each camera. Drawing
            // the second sphere would apply the requested opacity twice.
            innerSurface.enabled = !flat;
            outerSurface.sharedMaterial = flat ? unlitMaterial : grid ? gridMaterial : plainMaterial;
            if (!flat) innerSurface.sharedMaterial = outerSurface.sharedMaterial;
            unlit = flat;
            showingGrid = grid;
            tint.SetFloat(GridId, grid ? 1f : 0f);
        }
        if (color.HasValue)
        {
            lastColor = color;
            tint.SetColor(ColorId, color.Value);
        }
        outerSurface.SetPropertyBlock(tint);
        if (!flat) innerSurface.SetPropertyBlock(tint);
    }

    // Update is called once per frame
    void Update()
    {
        // A recording can omit a device or have a bad sample. Keep the HUD
        // active so a later frame or a seek can restore the shape.
        var shapes = MessageList.CurrentMessage.Spacecraft[scIndex].Ellipsoids;
        var myMsg = eIndex < shapes.Count ? shapes[eIndex] : null;
        if (!inSpriteMode && myMsg?.IsOn == 1 && HudGeometry.ValidEllipsoid(myMsg))
        {
            Color? color = null;
            if (myMsg.Color.Count >= 3)
            {
                float alpha = myMsg.Color.Count >= 4 ? myMsg.Color[3] / 255f : alphaValue;
                color = new Color(myMsg.Color[0] / 255f, myMsg.Color[1] / 255f, myMsg.Color[2] / 255f, alpha);
            }
            SetAppearance(myMsg.ShowGridLines == 1, myMsg.Unlit, color);
            myEllipsoid.SetActive(true);

            var center = myMsg.Position;
            var position = center.Count == 3
                ? new Vector3((float)center[0], (float)center[1], (float)center[2]) : Vector3.zero;
            var axes = myMsg.SemiMajorAxes;
            var scale = 2f * new Vector3((float)axes[0], (float)axes[1], (float)axes[2]);
            if (myMsg.UseBodyFrame == 1)
            {
                transform.localRotation = Quaternion.identity;
                position = OrbitVectorMath.TransformFromBSKCStoUnity(position);
                scale = OrbitVectorMath.TransformFromBSKCStoUnity(scale);
                scale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            }
            else
            {
                var hill = mySC.hillFrameAxes;
                if (hill.Count == 3) transform.rotation = Quaternion.LookRotation(hill[2], hill[1]);
                position.x = -position.x; // Hill axes are already in Unity's left-handed frame.
            }
            myEllipsoid.transform.localPosition = position;
            myEllipsoid.transform.localScale = scale;
        }
        else
        {
            myEllipsoid.SetActive(false);
        }
    }
    /// <summary>
    /// This receives a BroadcastMessage from the parent Spacecraft when
    /// going into sprite mode. Don't delete. 
    /// </summary>
    /// <param name="spriteOn">True if attached spacecraft is in sprite mode</param>
    public void ConfigureHUDForSpriteMode(bool spriteOn)
    {
        inSpriteMode = spriteOn;
    }

}
