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
using UnityEngine.UI;
using TMPro;
/// <summary>
/// Handles user input to the File>Compress Messages Panel
/// that is available to reduce total message count in
/// a live-streamed scenario
/// </summary>
public class CompressMessagesPanelMethods : MonoBehaviour
{
    [Header("Panel GUI")]
    public TMP_InputField numerator;
    public TMP_InputField denominator;
    public Button ApplyButton;
    public Button CancelButton;
    public TextMeshProUGUI errorText;

    private void Start()
    {
        ApplyButton.onClick.AddListener(ApplyCompression);
        CancelButton.onClick.AddListener(CancelCompression);
        numerator.text = "1";
        denominator.text = "2";
        numerator.onValueChanged.AddListener(UpdateWarningText);
        denominator.onValueChanged.AddListener(UpdateWarningText);
        UpdateWarningText("");
    }

    private bool TryReadFraction(out int keep, out int total)
    {
        bool validKeep = int.TryParse(numerator.text, out keep);
        bool validTotal = int.TryParse(denominator.text, out total);
        return validKeep && validTotal && keep > 0 && keep < total;
    }

    private void ApplyCompression()
    {
        if (!TryReadFraction(out int keep, out int total)) return;

        // Both actual lines rebuild from the new history version on their next draw.
        MessageList.CompressLiveMessages(keep, total);
        gameObject.SetActive(false);
    }

    private void CancelCompression()
    {
        gameObject.SetActive(false);
    }

    private void UpdateWarningText(string unused)
    {
        ApplyButton.interactable = TryReadFraction(out int keep, out int total);
        errorText.text = ApplyButton.interactable
            ? $"First {keep} of {total} retained ({100.0 * keep / total:0.0}%). Restart boundaries, dialogs, locations and quad maps are always retained." +
              (MessageList.PreserveCameraSample ? " The latest camera frame is always kept." : "")
            : "Enter a fraction between 0 and 1 using whole numbers.";
    }
}
