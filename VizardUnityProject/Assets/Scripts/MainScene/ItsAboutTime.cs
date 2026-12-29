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
using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using VizProtobufferMessage;
/// <summary>
/// Handles setting the current vizMessage to be displayed, also sets
/// the playback rate (real time or data rate), and updates the time
/// display text.
/// </summary>
public class ItsAboutTime : MonoBehaviour
{
    [Header("GUI Components (Playback Bar)")]
    public TextMeshProUGUI simTimeElapsedText;
    public TextMeshProUGUI playbackSpeedText;
    public GameObject realTimeLabel;
    public GameObject dataRateDisplay;
    public TextMeshProUGUI dataRateText;
    public Button playPauseButton;
    public TextMeshProUGUI timeButtonText;
    public Image playImage;
    public Image pauseImage;
    [Header("GUI Components (Time Menu)")]
    public Toggle dataRateDisplayToggle;
    public GameObject fpsDisplay;
    public Toggle display24HrToggle;
    public Toggle toggleRealTimePlayback;
    public TMP_InputField goToIndexInput;

    private bool showSimElapsedTime = true; //False will show epoch time
    private bool runInRealTimeMode;
    private bool show24HrClock;

    private float playbackControlMultiplier = 1;
    private double playbackSpeed;
    private int fps;
    private bool firstCycle = true;

    private DateTime epoch = new DateTime(2019, 1, 1);
    private VizMessage.Types.EpochDateTime appliedEpoch;
    private (DateTime time, bool use24Hours)? displayedMissionTime;
    private DateTime systemRestartTime;
    private double simRestartSeconds;
    private double PlaybackSeconds => simRestartSeconds +
        (DateTime.Now - systemRestartTime).TotalSeconds * playbackControlMultiplier;
    
    private readonly double playbackFilter = 0.95f;

    //Data rate playback variables
    private int unityFrameCount = 1;

    //Real time playback calculation variables
    private DateTime systemTimeAtCurrentMsgDisplayStart;
    private double simTimeOfCurrentMsg;

    // Start is called before the first frame update
    void Start()
    {
        ApplyUserSettings();
        CalculateEpoch();
        goToIndexInput.onSubmit.AddListener(GoToMessage);
    }

    private void ApplyUserSettings()
    {
        VizMessage.Types.VizSettingsPb userSettings = MessageList.FirstMessage.Settings;
        if (userSettings != null)
        {
            if (userSettings.Show24HrClock == 1)
            {
                show24HrClock = true;
                display24HrToggle.isOn = true;
            }

            if (userSettings.ShowDataRateDisplay == 1)
            {
                dataRateDisplayToggle.isOn = true;
            }

            if (userSettings.ShowMissionTime == 1)
            {
                showSimElapsedTime = false;
            }
        }
    }

    public void TimePanelEnabled()
    {
        toggleRealTimePlayback.isOn = runInRealTimeMode;
    }

    private void CalculateEpoch()
    {
        var vizEpoch = MessageList.CurrentEpoch;
        if (vizEpoch == appliedEpoch) return;
        appliedEpoch = vizEpoch;
        if (vizEpoch != null)
        {
            try
            {
                Debug.LogFormat("{0}/{1}/{2} - {3}:{4}:{5}", vizEpoch.Year, vizEpoch.Month, vizEpoch.Day,
                    vizEpoch.Hours, vizEpoch.Minutes, vizEpoch.Seconds);
                int wholeSeconds = (int)vizEpoch.Seconds;
                long fraction = (long)Math.Round((vizEpoch.Seconds - wholeSeconds) * TimeSpan.TicksPerSecond);
                epoch = new DateTime(vizEpoch.Year, vizEpoch.Month, vizEpoch.Day, vizEpoch.Hours, vizEpoch.Minutes,
                    wholeSeconds).AddTicks(fraction);
            }
            catch
            {
                VizardGUISettings.UpdateErrorMessages(String.Format(
                    "Could not convert EpochDateTime message contents into System DateTime. User provided: {0}/{1}/{2} - {3}:{4}:{5}. Set epoch to BSK default.",
                    vizEpoch.Year, vizEpoch.Month, vizEpoch.Day, vizEpoch.Hours, vizEpoch.Minutes, vizEpoch.Seconds));
                epoch = new DateTime(2019, 1, 1, 0, 0, 0);
            }
        }
        else
        {
            //Set the epoch to the bsk default value
            epoch = new DateTime(2019, 1, 1, 0, 0, 0);
        }
    }

    // Instrument cameras request a hold in Update. Latch it after all cameras
    // run, so even several physics ticks cannot advance past a pending exposure.
    private VizMessage.Types.TimeStamp requestedExposure, heldExposure;
    // File playback can start on a due sample while the HD catalog is still cold.
    private const double ScheduledExposureTimeout = 15; // [s]
    private double exposureWaitStart;

    private bool HoldingCurrentExposure => heldExposure != null && !DataManager.IsLiveSim &&
        MessageList.TimestepsTotal > 0 && MessageList.DesiredNextIndex == -1 &&
        ReferenceEquals(heldExposure, MessageList.CurrentMessage.CurrentTime);

    internal bool ReadyForScheduledImage(VizMessage.Types.TimeStamp sample)
    {
        if (!VizardGUISettings.UseAtmosphereShaderIfAvailable ||
            !CelestialBodyStateUtilities.AnyAtmosphereLoadPending) return true;

        double now = Time.realtimeSinceStartupAsDouble;
        if (!ReferenceEquals(heldExposure, sample)) exposureWaitStart = now;
        if (CameraAtmosphereWait.SelectedAtmospheresReady(now - exposureWaitStart >= ScheduledExposureTimeout)) return true;
        requestedExposure = sample;
        return false;
    }

    private void LateUpdate()
    {
        // A disabled or removed camera stops renewing its request. Exclude
        // time spent waiting from the real-time playback clock.
        if (requestedExposure == null && runInRealTimeMode && HoldingCurrentExposure)
            ResetSystemAndSimStartTimes();
        heldExposure = requestedExposure;
        requestedExposure = null;
    }

    void FixedUpdate()
    {
        if ((VizardGUISettings.AssetLoadingComplete) && (DataManager.FirstMessageDisplayed))
        {
            // Let the camera render the selected live or recorded sample before advancing.
            if (AtomicImageBuffer.IsRequestPending || HoldingCurrentExposure) return;
            if (DataManager.IsLiveSim && DataManager.DisplayMostRecentMessage)
            {
                // Consume this notification before reading the tail. A later
                // arrival can raise it again, while an idle stream stays seekable.
                DataManager.DisplayMostRecentMessage = false;
                CheckForEndOfAvailableMessagesAndSetNextIndex(MessageList.TimestepsTotal - 1);
            }
 
            double newPlaybackSpeed = playbackSpeed;
            if (!MessageList.PlaybackPaused)
            {
                if (runInRealTimeMode)
                {
                    RealTimePlaybackUpdate();
                }
                else
                {
                    newPlaybackSpeed = DataRatePlaybackUpdate();
                }
                UpdateFPSDisplay();
            }
            RefreshTimeDisplays(newPlaybackSpeed);
        }
        else
        {
            MessageList.CurrentIndex = 0;
            EnablePlaybackControls(false);
        }

        if (VizardGUISettings.StartupCount < 10)
        {
            VizardGUISettings.StartupCount++;
            if (VizardGUISettings.StartupCount == 10)
            {
                VizardGUISettings.PopRemoteAssetLoadFromList("",false);
            }
        }
    }

    private void RefreshTimeDisplays(double newPlaybackSpeed)
    {
        //Either mode will require elapsed time and epoch updates:
        if (showSimElapsedTime)
        {
            UpdateSimElapsedTimeDisplay();
        }
        else
        {
            UpdateMissionDateTimeDisplay();
        }

        UpdatePlaybackSpeedDisplay(newPlaybackSpeed);
    }

    private double DataRatePlaybackUpdate()
    {
        double newPlaybackSpeed = playbackSpeed;
        if (playbackControlMultiplier >= 1)
        {
            CheckForEndOfAvailableMessagesAndSetNextIndex(MessageList.CurrentIndex +
                                                          (int) playbackControlMultiplier);
            newPlaybackSpeed = TimeMsgUpdate();
        }
        else
        {
            float unityFramesToNextIndex = 1f / playbackControlMultiplier;
            unityFrameCount += 1;
            if (unityFrameCount >= unityFramesToNextIndex)
            {
                unityFrameCount = 0;
                CheckForEndOfAvailableMessagesAndSetNextIndex(MessageList.CurrentIndex + 1);
                newPlaybackSpeed = TimeMsgUpdate();
            }
        }

        return newPlaybackSpeed;
    }

    private void RealTimePlaybackUpdate()
    {
        int current = MessageList.CurrentIndex;
        int next = current + 1;
        if (MessageList.DesiredNextIndex != -1)
        {
            CheckForEndOfAvailableMessagesAndSetNextIndex(MessageList.DesiredNextIndex);
            return;
        }

        double deadline;
        if (next < MessageList.TimestepsTotal && !MessageList.IsRunStart(next))
        {
            // Multiple samples can fall within one physics tick. Select the
            // last one due, leaving command consumers to replay the whole span.
            double elapsed = PlaybackSeconds;
            if (MessageList.PlaybackSecondsAt(next) > elapsed) return;
            while (next + 1 < MessageList.TimestepsTotal && !MessageList.IsRunStart(next + 1) &&
                   MessageList.GetMessageAtIndex(next) != null &&
                   MessageList.PlaybackSecondsAt(next + 1) <= elapsed)
                next++;
            if (MessageList.GetMessageAtIndex(next) == null)
                next = MessageList.LastDueFileIndex(next, elapsed);
            CheckForEndOfAvailableMessagesAndSetNextIndex(next);
            // A synchronous refill leaves the selection pending. Finish it
            // on this tick so small buffers do not throttle the playback clock.
            if (MessageList.DesiredNextIndex != -1)
                CheckForEndOfAvailableMessagesAndSetNextIndex(MessageList.DesiredNextIndex);
            return;
        }
        else
        {
            // A new run or file wrap has no increasing next timestamp. Give
            // the final sample one local interval before rebasing the clock.
            if (next >= MessageList.TimestepsTotal && DataManager.IsLiveSim) return;
            double now = MessageList.CurrentMessage.CurrentTime.SimTimeElapsed / 1e9;
            double interval = current > 0 && !MessageList.IsRunStart(current)
                ? now - MessageList.PlaybackSecondsAt(current - 1) : 0;
            deadline = now + Math.Max(0, interval);
        }
        if (PlaybackSeconds >= deadline) CheckForEndOfAvailableMessagesAndSetNextIndex(next);
    }

    public void EnablePlaybackControls(bool controlsOn, bool stayPaused = false)
    {
        if (SingleFrameRecording) controlsOn = false;
        playPauseButton.gameObject.SetActive(controlsOn);
        if (controlsOn)
        {
            if (!stayPaused)
            {
                SetupResumePlayback();
            }
        }
        else
        {
            SetupPausePlayback();
            playbackSpeedText.text = "PAUSED";
        }
    }

    private double TimeMsgUpdate()
    {
        TimeSpan elapsedSystemTime = DateTime.Now - systemTimeAtCurrentMsgDisplayStart;
        double elapsedSimTime = MessageList.CurrentMessage.CurrentTime.SimTimeElapsed / 1e9 - simTimeOfCurrentMsg;
        systemTimeAtCurrentMsgDisplayStart = DateTime.Now;
        simTimeOfCurrentMsg = MessageList.CurrentMessage.CurrentTime.SimTimeElapsed / 1e9;
        if ((elapsedSimTime < 0) || (elapsedSystemTime.TotalSeconds <= 0))
        {
            return playbackSpeed;
        }

        return elapsedSimTime / elapsedSystemTime.TotalSeconds;
    }

    public void IncreasePlaybackSpeed()
    {
        if (!MessageList.PlaybackPaused)
        {
            playbackControlMultiplier *= 2f;
            UpdateDataRateDisplay();
            if (runInRealTimeMode)
            {
                ResetSystemAndSimStartTimes();
            }
        }
    }

    public void DecreasePlaybackSpeed()
    {
        if (!MessageList.PlaybackPaused)
        {
            playbackControlMultiplier /= 2f;
            UpdateDataRateDisplay();
            if (runInRealTimeMode)
            {
                ResetSystemAndSimStartTimes();
            }
        }
    }

    private void SetupResumePlayback()
    {
        playImage.transform.gameObject.SetActive(false);
        pauseImage.transform.gameObject.SetActive(true);
        playPauseButton.targetGraphic = pauseImage;
        ResetSystemAndSimStartTimes();
        MessageList.PlaybackPaused = false;
        realTimeLabel.SetActive(true);
        UpdateDataRateDisplay();
    }

    private void SetupPausePlayback()
    {
        playImage.transform.gameObject.SetActive(true);
        pauseImage.transform.gameObject.SetActive(false);
        playPauseButton.targetGraphic = playImage;
        MessageList.PlaybackPaused = true;
        realTimeLabel.SetActive(false);
        UpdateDataRateDisplay();
    }

    private static bool SingleFrameRecording => !DataManager.IsLiveSim && MessageList.TimestepsTotal == 1;

    public void TogglePlaybackPause()
    {
        if (VizardGUISettings.AssetLoadingComplete && !SingleFrameRecording)
        {
            if (MessageList.PlaybackPaused)
            {
                SetupResumePlayback();
            }
            else
            {
                SetupPausePlayback();
            }
        }
    }

    public void ApplyLiveSettingsPause()
    {
        SetupPausePlayback();
    }

    private void UpdateSimElapsedTimeDisplay()
    {
        displayedMissionTime = null;
        // Round once so the carry reaches minutes, hours and days.
        double elapsed = MessageList.CurrentMessage.CurrentTime.SimTimeElapsed; // [ns]
        long tenths = (long)Math.Round(Math.Abs(elapsed) / 1e8, MidpointRounding.AwayFromZero);
        long seconds = tenths / 10; // [s]
        string sign = elapsed < 0 && tenths > 0 ? "-" : "";
        simTimeElapsedText.text = $"Sim Time Elapsed: {sign}{seconds / 86400:D2}:{seconds / 3600 % 24:D2}:" +
                                  $"{seconds / 60 % 60:D2}:{seconds % 60:D2}.{tenths % 10}";
    }

    // Visual effects use the same clock as the mission time display, including paused seeks.
    internal double DisplaySeconds => runInRealTimeMode && !MessageList.PlaybackPaused &&
        !(DataManager.IsLiveSim && MessageList.CurrentIndex == MessageList.TimestepsTotal - 1)
        ? PlaybackSeconds : MessageList.CurrentMessage.CurrentTime.SimTimeElapsed / 1e9;

    private void UpdateMissionDateTimeDisplay()
    {
        CalculateEpoch();
        double seconds = DisplaySeconds; // [s]

        // A paused seek can change both the elapsed time and the applicable epoch.
        DateTime missionTime = epoch.AddTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));
        if (displayedMissionTime == (missionTime, show24HrClock)) return;
        displayedMissionTime = (missionTime, show24HrClock);
        simTimeElapsedText.text = CreateEpochDisplayString(missionTime);
    }

    private string CreateEpochDisplayString(DateTime missionTime)
    {
        string displayString;
        if (show24HrClock)
        {
            displayString = "Mission Time: " + missionTime.ToString("yyyy MMM dd  HH:mm:ss");
        }
        else
        {
            displayString = "Mission Time: " + missionTime.ToString("yyyy MMM dd  hh:mm:ss tt");
        }

        return displayString;
    }

    private void UpdatePlaybackSpeedDisplay(double newSpeed)
    {
        if (!MessageList.PlaybackPaused)
        {
            double filteredPlaybackSpeed = CalculatePlaybackSpeed(newSpeed);
            playbackSpeed = filteredPlaybackSpeed;
            if (playbackSpeed >= 1)
            {
                if (playbackSpeed >= 100)
                {
                    playbackSpeedText.text = playbackSpeed.ToString("F0") + "x";
                }
                else
                {
                    playbackSpeedText.text = playbackSpeed.ToString("F1") + "x";
                }
            }
            else
            {
                float denominator = (float) (1 / playbackSpeed);
                if ((int) denominator == 1)
                {
                    playbackSpeedText.text = "1x";
                }
                else
                {
                    playbackSpeedText.text = "1/" + (int) denominator + "x";
                }
            }
        }
        else
        {
            playbackSpeedText.text = "PAUSED";
        }
    }

    private double CalculatePlaybackSpeed(double newSpeed)
    {
        double filteredPlaybackSpeed;
        if (runInRealTimeMode)
        {
            filteredPlaybackSpeed = playbackControlMultiplier;
        }
        else
        {
            filteredPlaybackSpeed = playbackFilter * playbackSpeed + (1 - playbackFilter) * newSpeed;
            if (firstCycle)
            {
                firstCycle = false;
                return newSpeed;
            }
        }

        return filteredPlaybackSpeed;
    }


    public void ToggleTimeDisplay()
    {
        showSimElapsedTime = !showSimElapsedTime;
        timeButtonText.text = showSimElapsedTime ? "  Show Mission Time  ( t )" : "  Show Sim Time        ( t )";
    }

    private void CheckForEndOfAvailableMessagesAndSetNextIndex(int proposedNextIndex)
    {
        int previous = MessageList.CurrentIndex;
        if (proposedNextIndex >= MessageList.TimestepsTotal)
        {
            if (DataManager.IsLiveSim)
            {

                MessageList.SetNextIndex(MessageList.TimestepsTotal-1);
                DataManager.DisplayMostRecentMessage = false;
            }
            else
            {
                MessageList.SetNextIndex(0);
            }
        }
        else
        {
            MessageList.SetNextIndex(proposedNextIndex);
        }

        // A buffered selection can take two calls. Rebase only when the
        // new run's frame is actually selected, never on the held sample.
        int selected = MessageList.CurrentIndex;
        if (runInRealTimeMode && MessageList.DesiredNextIndex == -1 &&
            ((selected != previous && MessageList.IsRunStart(selected)) || selected < previous ||
             (!DataManager.IsLiveSim && MessageList.TimestepsTotal == 1)))
            ResetSystemAndSimStartTimes();
    }

    private void ResetSystemAndSimStartTimes()
    {
        systemRestartTime = DateTime.Now;
        simRestartSeconds = MessageList.CurrentMessage.CurrentTime.SimTimeElapsed / (1e9);
    }

    public void SetArchiveFraction(float fractionValue)
    {
        int nextIndex = Mathf.FloorToInt(fractionValue * MessageList.TimestepsTotal);
        if (nextIndex >= MessageList.TimestepsTotal)
        {
            nextIndex = MessageList.TimestepsTotal - 1;
        }
        else if (nextIndex <= 0)
        {
            nextIndex = 0;
        }

        SeekToIndex(nextIndex);
    }

    private void SeekToIndex(int index)
    {
        MessageList.SetNextIndex(index, true);
        if (MessageList.DesiredNextIndex != -1) MessageList.SetNextIndex(index, true);
        if (runInRealTimeMode && MessageList.CurrentIndex == index && MessageList.DesiredNextIndex == -1)
            ResetSystemAndSimStartTimes();
    }

    public float GetArchiveFraction()
    {
        // Prevent jitter of slider when new frames are added but the current index isn't immediately updated
        if (DataManager.IsLiveSim && MessageList.CurrentIndex + 2 >= MessageList.TimestepsTotal)
        {
            return 1;
        }

        float tempIndex = MessageList.CurrentIndex;
        float totalIndices = MessageList.TimestepsTotal;
        float archiveFraction = tempIndex / totalIndices;

        return archiveFraction;
    }

    public void TogglePlaybackMode(bool realTimeOn)
    {
        if (realTimeOn)
        {
            dataRateDisplay.SetActive(false);
            ResetSystemAndSimStartTimes();
            playbackControlMultiplier = 1;
            runInRealTimeMode = true;
        }
        else
        {
            dataRateDisplay.SetActive(dataRateDisplayToggle.isOn);

            playbackControlMultiplier = 1;
            runInRealTimeMode = false;
        }

        UpdateDataRateDisplay();
    }

    public void SetPlaybackControlMultiplier(int pow)
    {
        playbackControlMultiplier = Mathf.Pow(2, pow);
        UpdateDataRateDisplay();
        if (runInRealTimeMode)
        {
            ResetSystemAndSimStartTimes();
        }
    }

    public void Toggle24HrClockDisplay(bool use24Hr)
    {
        show24HrClock = use24Hr;
    }

    public void ToggleDataRateDisplay(bool showDataRate)
    {
        if (showDataRate)
        {
            if (!runInRealTimeMode)
            {
                dataRateDisplay.SetActive(true);
                UpdateDataRateDisplay();
            }
        }
        else
        {
            dataRateDisplay.SetActive(false);
        }
    }

    public void ToggleFPSDisplay(bool showFPS)
    {
        if (showFPS)
        {
            if (!runInRealTimeMode)
            {
                fpsDisplay.SetActive(true);
                UpdateFPSDisplay();
            }
        }
        else
        {
            fpsDisplay.SetActive(false);
        }
    }

    private void UpdateDataRateDisplay()
    {
        if (dataRateDisplay.activeSelf)
        {
            if ((!runInRealTimeMode) && (!MessageList.PlaybackPaused))
            {
                if (playbackControlMultiplier < 1)
                {
                    dataRateText.text = $"1/{(int) (1 / playbackControlMultiplier)} msg / frame";
                }
                else
                {
                    dataRateText.GetComponent<TextMeshProUGUI>().text =
                        $"{playbackControlMultiplier} msg / frame";
                }
            }
            else
            {
                dataRateText.GetComponent<TextMeshProUGUI>().text = "";
            }
        }
    }

    private void UpdateFPSDisplay()
    {
        if (fpsDisplay.activeSelf)
        {
            if (fps == 0)
            {
                fps = (int) (1f / Time.unscaledDeltaTime);
            }
            else
            {
                int newFPS = (int) (1f / Time.unscaledDeltaTime);
                fps = (int) (playbackFilter * fps + newFPS * (1 - playbackFilter));
            }

            //Add a low pass filter
            fpsDisplay.GetComponent<Text>().text = fps.ToString() + "  FPS";
        }
    }

    public void GoToMessage(string goToID)
    {
        int messageID = int.Parse(goToID);
        if ((messageID > 0) && (messageID <= MessageList.TimestepsTotal))
        {
            SeekToIndex(messageID - 1);
        }
    }

    public string VR_RadialMenuGetPlaybackSpeed()
    {
        if (!MessageList.PlaybackPaused)
        {
            if (playbackSpeed >= 1)
            {
                return playbackSpeed.ToString("F0") + "x";
            }

            float denominator = (float) (1 / playbackSpeed);
            if ((int) denominator == 1)
            {
                return "1x";
            }

            return "1/" + (int) denominator + "x";
        }

        return "PAUSED";
    }
}
