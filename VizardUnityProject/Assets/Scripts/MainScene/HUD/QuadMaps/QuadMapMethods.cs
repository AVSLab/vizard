/*
// ISC License

// Copyright (c) 2025, Autonomous Vehicle Systems Lab, University of Colorado at Boulder

// Permission to use, copy, modify, and/or distribute this software for any
// purpose with or without fee is hereby granted, provided that the above
// copyright notice and this permission notice appear in all copies.

// THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES
// WITH REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF
// MERCHANTABILITY AND FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR
// ANY SPECIAL, DIRECT, INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES
// WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS, WHETHER IN AN
// ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION, ARISING OUT OF
// OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THIS SOFTWARE.

// */
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using VizProtobufferMessage;
using MapState = MessageList.MapState;
/// <summary>
/// Sets up and updates a Quad Map object
/// </summary>

public class QuadMapMethods : MonoBehaviour
{
    private int quadMapID;
    private string parentBodyName;
    private bool parentIsSC;
    private GameObject myLabel;
    private bool spriteMode;
    private bool hidden;
    private bool beforeCreation;
    public MeshFilter mf;
    public GameObject meshObject;
    private Mesh ownedMesh;
    private Material ownedMaterial;
    private Material originalMaterial;
    public GameObject labelLocation;
    private float parentBodyRadius;
    private readonly float bodyOffsetFactor = 1.002f;

    private List<Vector3> vertices = new List<Vector3>();
    private SortedList<int, MapState> myMessages = new();
    private int firstIndex;
    private int currentAppliedMsgIndex;
    private Camera cameraToUse;
    
    private readonly int layerMask = ((1 << 7) |(1 << 9) | (1 << 11) | (1 << 24)); //7=UnlitSC, 9=TrueBodySizeColliders, 11 = Spacecraft, 24 = LabelMarkers

    internal void RemapAfterCompression(int[] retainedBefore)
    {
        var remapped = new SortedList<int, MapState>(myMessages.Count);
        foreach (var entry in myMessages) remapped.Add(retainedBefore[entry.Key], entry.Value);
        myMessages = remapped;
        firstIndex = retainedBefore[firstIndex];
        currentAppliedMsgIndex = retainedBefore[currentAppliedMsgIndex];
    }

    private int DefinitionAt(int frame)
    {
        var keys = myMessages.Keys;
        int lo = 0, hi = keys.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (keys[mid] <= frame) lo = mid + 1;
            else hi = mid;
        }
        return lo == 0 ? -1 : keys[lo - 1];
    }

    void FixedUpdate()
    {
        if (myMessages.Count == 0) return;
        int currentIndex = MessageList.CurrentIndex;
        bool before = currentIndex < firstIndex;
        if (beforeCreation != before)
        {
            beforeCreation = before;
            RefreshVisibility();
        }
        if (!before)
        {
            int correctIndex = DefinitionAt(currentIndex);
            if (correctIndex != currentAppliedMsgIndex)
            {
                if (ApplyQuadMapSettings(myMessages[correctIndex], myMessages[currentAppliedMsgIndex]))
                    currentAppliedMsgIndex = correctIndex;
            }

            if (VizardGUISettings.ShowQuadMapLabels)
            {
                myLabel.GetComponent<TextMeshProUGUI>().enabled = CheckLabelLocationVisibleInCamera();
            }
        }
    }

    public bool InitializeQuadMap(VizMessage.Types.QuadMap myMapMsg, int msgIndex)
    {
        if (myMapMsg.Vertices.Count == 0 || !CheckMap(myMapMsg)) return false;
        cameraToUse = MainCameraUtilities.MainCamera;
        quadMapID = myMapMsg.ID;

        bool parentFound = false;
        if (myMapMsg.ParentBodyName != "")
        {
            parentFound = SetParentBody(myMapMsg.ParentBodyName);
        }
        else
        {
            VizardGUISettings.UpdateErrorMessages($"Quad Map {myMapMsg.ID}: Could not build quad map because Parent Body Name was empty string.", true);
        }

        if (parentFound)
        {
            CreateQuads(myMapMsg.Vertices.ToArray());
            if (myMapMsg.Color.Count >= 3)
            {
                SetColor(myMapMsg.Color);
            }
            else
            {
                VizardGUISettings.UpdateErrorMessages($"Quad Map {myMapMsg.ID}: Could not build quad map because color was not specified.", true);
                return false;
            }

            myMessages[msgIndex] = MapState.Merge(null, myMapMsg);
            firstIndex = msgIndex;
            name = "QuadMap" + quadMapID;
            InitializeLocationMarker();
            currentAppliedMsgIndex = msgIndex;
            SetLabel(myMapMsg.Label);
            hidden = myMapMsg.IsHidden;
            RefreshVisibility();

            return true;
        }
        return false;
    }

    private static bool CheckMap(VizMessage.Types.QuadMap map)
    {
        string error = MessageList.QuadMapError(map);
        if (error == null) return true;
        VizardGUISettings.UpdateErrorMessages($"Ignoring quad map {map.ID}. {error}");
        return false;
    }

    public void UpdateQuadMapSettings(VizMessage.Types.QuadMap myMapMsg, int msgIndex)
    {
        if (!CheckMap(myMapMsg)) return;
        myMessages.TryGetValue(currentAppliedMsgIndex, out var applied);
        int previousIndex = DefinitionAt(msgIndex);
        var previous = previousIndex < 0 ? null : myMessages[previousIndex];
        var effective = MapState.Merge(previous, myMapMsg);
        // Do not let an unresolved parent become the basis of later sparse
        // commands or displace the last good definition during headless runs.
        if (effective != applied && !ApplyQuadMapSettings(effective, applied)) return;
        if (effective == previous)
        {
            currentAppliedMsgIndex = previousIndex;
            return;
        }
        // Unsaved OpNav runs have no interactive rewind. The merged
        // definition already contains every field needed by the next frame.
        if (MessageList.RollingHeadless) myMessages.Clear();
        if (myMessages.Count == 0 || msgIndex < firstIndex) firstIndex = msgIndex;
        myMessages[msgIndex] = effective;
        currentAppliedMsgIndex = msgIndex;
    }

    private bool ApplyQuadMapSettings(MapState map, MapState previous)
    {
        // Hidden commands still update the definition. Rewinds restore a complete
        // snapshot, while a label or visibility change can reuse the current mesh.
        bool reparent = map.ParentBodyName.Length != 0 && map.ParentBodyName != parentBodyName;
        if (reparent && !SetParentBody(map.ParentBodyName)) return false;
        hidden = map.IsHidden;
        bool changed = previous == null ||
            (map.Vertices != previous.Vertices && !map.Vertices.Equals(previous.Vertices));
        if (map.Vertices.Count != 0 && (reparent || changed))
        {
            CreateQuads(map.Vertices.ToArray());
            InitializeLocationMarker();
        }
        if (!map.Color.Equals(previous?.Color)) SetColor(map.Color);
        if (myLabel && map.Label != previous?.Label)
            UpdateLabel(map.Label == "NOLABEL" ? "" : map.Label);
        RefreshVisibility();
        return true;
    }

    private bool SetParentBody(string bodyName)
    {
        if (bodyName != parentBodyName)
        {
            GameObject newParent = CelestialBodyStateUtilities.GetGameObjectWithBodyName(bodyName);
            if (newParent != null)
            {
                parentBodyName = bodyName;
                transform.SetParent(newParent.transform);
                transform.localPosition = Vector3.zero;
                transform.localScale = bodyOffsetFactor * Vector3.one;
                transform.localRotation = Quaternion.Euler(0, 0, 0);
                
                if (newParent.CompareTag("Spacecraft"))
                {
                    parentBodyRadius = 1f;
                    ConfigureHUDForSpriteMode(newParent.GetComponent<SpacecraftController>().GetSpriteOnLastFrame());
                }
                else
                {
                    if (!newParent.CompareTag("Sun"))
                    {
                        parentBodyRadius = newParent.GetComponent<PlanetController>().planetRadius;
                        ConfigureHUDForSpriteMode(newParent.GetComponent<PlanetController>().planetSprite.activeSelf);
                    }
                    else
                    {
                        parentBodyRadius = newParent.GetComponent<SunBuilder>().sunRadius;
                        ConfigureHUDForSpriteMode(false);
                    }
                }
                return true;
            }
            VizardGUISettings.UpdateErrorMessages($"QuadMap {quadMapID} failed: Could not find \"{bodyName}\" in instantiated objects. Matching is case-sensitive.");
            return false;
        }
        return true;
    }
    private void CreateQuads(double[] quadVertices)
    {
        if (!ownedMesh)
        {
            ownedMesh = new Mesh();
            mf.sharedMesh = ownedMesh;
        }
        ownedMesh.Clear();
        // Select the index width before assigning vertices and triangles, including on rewind.
        var format = quadVertices.Length / 3 > ushort.MaxValue
            ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        if (ownedMesh.indexFormat != format) ownedMesh.indexFormat = format;
        CreateVertices(quadVertices);
        CreateTris();
        CreateNormals();
        CreateUV();
    }
    private void CreateVertices(double[] vertexArray)
    {
        vertices = new List<Vector3>();
        for (int i = 0; i < vertexArray.Length; i += 3)
        {
            //Convert to Unity CS from BSK CS for each vertex
            Vector3 newVector = new Vector3((float) vertexArray[i + 1], (float) vertexArray[i + 2], (float) -vertexArray[i]);
            newVector /= parentBodyRadius;
            vertices.Add(newVector);
        }
        ownedMesh.vertices = vertices.ToArray();
    }

    private void CreateTris()
    {
        int[] tri = new int[vertices.Count*3]; // 4 vertices per quad, 2 triangles per quad, 3 tris per triangle, x2 to have a face on both sides

        int j = 0;
         for (int i = 0; i < vertices.Count; i+=4)
         {
             tri[j] = i;
             tri[j + 1] = i + 2;
             tri[j + 2] = i + 1;
        
             tri[j + 3] = i ;
             tri[j + 4] = i + 3;
             tri[j + 5] = i + 2;
             j += 6;
         }
         
        for (int i = 0; i < vertices.Count; i+=4)
        {
            tri[j] = i;
            tri[j + 1] = i + 1;
            tri[j + 2] = i + 2;

            tri[j + 3] = i + 2;
            tri[j + 4] = i + 3;
            tri[j + 5] = i;
            j += 6;
        }

        ownedMesh.triangles = tri;
    }

    private void CreateNormals()
    {
        Vector3[] normals = new Vector3[vertices.Count];
        for (int i = 0; i < vertices.Count; i+=4)
        {
            normals[i] = vertices[i];
            normals[i+1] = vertices[i];
            normals[i+2] = vertices[i];
            normals[i+3] = vertices[i];
        }

        ownedMesh.normals = normals;
    }

    private void CreateUV()
    {
        Vector2[] uv = new Vector2[vertices.Count];

        for (int k = 0; k < vertices.Count; k+=4)
        {
            uv[k] = new Vector2(0, 0);
            uv[k+1] = new Vector2(1, 0);
            uv[k+2] = new Vector2(0, 1);
            uv[k+3] = new Vector2(1, 1);
        }

        ownedMesh.uv = uv;
    }

    private void SetColor(Google.Protobuf.Collections.RepeatedField<int> color)
    {
        if (color.Count < 3) return;
        if (!ownedMaterial)
        {
            var renderer = meshObject.GetComponent<MeshRenderer>();
            originalMaterial = renderer.sharedMaterial;
            ownedMaterial = new Material(originalMaterial);
            renderer.sharedMaterial = ownedMaterial;
        }
        ownedMaterial.color = new Color(color[0] / 255f, color[1] / 255f, color[2] / 255f,
            color.Count >= 4 ? color[3] / 255f : 1f);
    }

    private void OnDestroy()
    {
        if (myLabel) Destroy(myLabel);
        if (ownedMesh)
        {
            if (mf && mf.sharedMesh == ownedMesh) mf.sharedMesh = null;
            Destroy(ownedMesh);
            ownedMesh = null;
        }
        if (ownedMaterial)
        {
            if (meshObject && meshObject.TryGetComponent<MeshRenderer>(out var renderer) &&
                renderer.sharedMaterial == ownedMaterial)
                renderer.sharedMaterial = originalMaterial;
            Destroy(ownedMaterial);
            ownedMaterial = null;
        }
    }

    private void InitializeLocationMarker()
    {
        // Mesh and label are siblings under the body-relative map transform.
        // Apply the radial lift in this frame, independent of the camera origin.
        labelLocation.transform.localPosition = 1.1f * ownedMesh.bounds.center;
    }

    private void SetLabel(string labelText)
    {
        string textToSet = (labelText == "NOLABEL") ? "" : labelText;
        myLabel = LabelMaker.CreateLabel(textToSet, "Label", labelLocation, new Vector2(0, 0), "QuadMaps", 0);
        myLabel.SetActive(VizardGUISettings.ShowQuadMapLabels&&(textToSet!=""));
    }

    private void UpdateLabel(string labelText)
    {
        myLabel.GetComponent<TextMeshProUGUI>().text = labelText;
        myLabel.SetActive(VizardGUISettings.ShowQuadMapLabels&&(labelText!=""));
    }
    /// <summary>
    /// This receives a BroadcastMessage from the parent Spacecraft when
    /// going into sprite mode. Don't delete. 
    /// </summary>
    /// <param name="spriteOn">True if attached spacecraft is in sprite mode</param>
    private void ConfigureHUDForSpriteMode(bool spriteOn)
    {
        spriteMode = spriteOn;
        RefreshVisibility();
    }

    internal bool ShowMeshForInstrument()
    {
        if (!spriteMode || hidden || beforeCreation || meshObject.activeSelf) return false;
        meshObject.SetActive(true);
        return true;
    }

    private void RefreshVisibility()
    {
        bool visible = !beforeCreation && !spriteMode && !hidden;
        meshObject.SetActive(visible);
        if (myLabel)
            myLabel.SetActive(visible && VizardGUISettings.ShowQuadMapLabels &&
                !string.IsNullOrEmpty(myLabel.GetComponent<TextMeshProUGUI>().text));
    }

    private bool CheckLabelLocationVisibleInCamera()
    {
        if (DataManager.FirstMessageDisplayed)
        {
            Vector3 origin = cameraToUse.transform.position;
            Vector3 direction = labelLocation.transform.position - origin;
            float maxDistance = direction.magnitude * 1.3f;

            if (Physics.Raycast(origin, direction, out var hit, maxDistance, layerMask))
            {
                if (labelLocation == hit.collider.gameObject)
                {
                    return true;
                }
            }
            return false;
        }

        return false;
    }
}
