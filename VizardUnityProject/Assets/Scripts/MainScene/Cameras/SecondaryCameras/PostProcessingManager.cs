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
/// Manages the available post-processing volumes (5 total)
/// for use by secondary cameras using Unity post-processing
/// effects per VizMessage.CameraConfig settings
/// </summary>
public class PostProcessingManager : MonoBehaviour
{
    private int availablePostProcessingLayer; // Only five layers available (so max of 4)

    public GameObject GetPostProcessingVolume(long camID)
    {
        if (availablePostProcessingLayer < 5)
        {
            availablePostProcessingLayer += 1;
            return transform.GetChild(availablePostProcessingLayer - 1).gameObject;
        }

        string errMsg = $"Vizard supports up to five post processing effect layers. The setup message for Camera ID: {camID} requested a post-processing layer, but as all five layers are already in use, post-processing effects were not applied for this camera. ";
        VizardGUISettings.UpdateErrorMessages(errMsg, true);
        return null;
    }
}
