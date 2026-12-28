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
using System.Collections.Generic;
using System.Threading;
using NetMQ;
using UnityEngine;
using Google.Protobuf;
using VizProtobufferMessage;

/// <summary>
/// Handles communication with live Basilisk simulation
/// </summary>
[DefaultExecutionOrder(-100)] // Select the requested frame before any scene poses are applied.
public class DirectCommunicationController : MonoBehaviour
{
    private ResSocket resSocket; //Response socket, used for two-way communication
    private SubSocket subSocket; //Subscribe socket, used for receive only communication
    private VizInputAccumulator vizInputs; //Vizard user inputs to live Basilisk sim to be communicated in next message

    private CancellationTokenSource stopping = new CancellationTokenSource();
    private LiveSceneCompatibility liveScene;
    private VizMessage.Types.TimeStamp lastAcceptedTime;
    private string pendingInputReset;
    private readonly object inputLock = new object();
    private bool rejectedUpdate;
    private bool waitingForSetup;
    private string pendingSceneError;

    //Timing data for measuring livestreaming metrics
    private DateTime imageRequestStartTime; //System time image request received from Basilisk sim

    private DateTime
        imageTransmitStartTime; //System time Vizard began to transmit the requested image back to Basilisk sim

    private DateTime imageTransmitEndTime; //System time Vizard finished transmitting the requested image

    public List<string> messageSubscriptions = new List<string>(); //Message types that socket is subscribed to

    void Awake()
    {
        DontDestroyOnLoad(this.gameObject); //Keep this instance alive from StartupScene to be used in Main Scene
        vizInputs = this.GetComponent<VizInputAccumulator>(); //Track Vizard user inputs to be communicated to Basilisk
    }

    /// <summary>
    /// Connect the Event Dialog Manager to the DirectComm controller
    /// to allow user choices on Event Dialogs to be communicated to Basilisk
    /// </summary>
    /// <param name="eventDialogMgr">Vizard Main Scene instance of EventDialogManager</param>
    public void ConnectEventDialogManager(EventDialogManager eventDialogMgr)
    {
        vizInputs.eventDialogManager = eventDialogMgr;

        //If the socket is for two-way communication, set any Basilisk specified hot keys 
        //that should be listened for and reported back to Basilisk
        if (!DataManager.SocketIsReceiveOnly)
        {
            VizProtobufferMessage.VizMessage.Types.VizSettingsPb settings = MessageList.FirstMessage.Settings;
            if (settings != null)
            {
                vizInputs.SetListenerStringForKeyboard(settings.KeyboardLiveInput);
            }
        }
    }

    /// <summary>
    /// Start the correct socket for the type of streaming communication chosen by the user
    /// </summary>
    /// <param name="address">Socket address to connect Vizard</param>
    /// <returns></returns>
    public bool StartCommunication(string address)
    {
        if (stopping.IsCancellationRequested)
        {
            stopping.Dispose();
            stopping = new CancellationTokenSource();
        }
        liveScene = null;
        rejectedUpdate = false;
        waitingForSetup = false;
        pendingSceneError = null;
        if (DataManager.SocketIsReceiveOnly) //Set up receive only socket
        {
            // Retries reuse this list. Subscription guard adapted from @stephen-ritter in AVSLab/vizard#3.
            AddSubscriptionIfMissing("SIM_UPDATE");
            AddSubscriptionIfMissing("SYNC_SETTINGS");

            //Create the subscription socket
            subSocket = new SubSocket(ReceiveVizMessageSubSocket, address, messageSubscriptions);
            //Start the socket
            return subSocket.Start();
        }

        //Create the response socket for two-way communication
        resSocket = new ResSocket(address, RequestCallback);
        //Start the socket
        return resSocket.Start();
    }

    private void AddSubscriptionIfMissing(string topic)
    {
        if (!messageSubscriptions.Contains(topic))
        {
            messageSubscriptions.Add(topic);
        }
    }

    /// <summary>
    /// Stop communication with Basilisk by stopping the socket in use
    /// </summary>
    public void StopSocket()
    {
        stopping.Cancel(); // Wake a worker awaiting the main thread before joining it.
        if (DataManager.SocketIsReceiveOnly)
        {
            subSocket.Stop();
        }
        else
        {
            resSocket.Stop();
        }

        NetMQConfig.Cleanup();
    }

    /// <summary>
    /// Returns the correct response for a Basilisk request message
    /// </summary>
    /// <param name="request">Current Basilisk request message</param>
    /// <returns></returns>
    internal NetMQMessage RequestCallback(NetMQMessage request)
    {
        NetMQMessage response = new NetMQMessage();
        string requestString = request.FrameCount == 0 ? "" : request[0].ConvertToString();
        if (requestString.StartsWith("REQUEST_IMAGE_", StringComparison.Ordinal))
            requestString = "REQUEST_IMAGE";
        if (requestString != "SIM_UPDATE" && request.FrameCount != 1)
            requestString = "";

        //Take the correct action for the Basilisk request
        switch (requestString)
        {
            case "PING":
                //Keep the socket alive
                response.Append("PONG");
                break;
            case "SIM_UPDATE":
                // DirectComm keeps two empty delimiter frames before the protobuf.
                var frame = request.FrameCount == 4 && request[1].MessageSize == 0 && request[2].MessageSize == 0
                    ? ParsePayload(request[3], VizMessage.Parser) : null;
                string mismatch = frame == null ? RejectMalformedUpdate() : AcceptLiveUpdate(frame);
                if (mismatch == null)
                {
                    response.Append("OK");
                }
                else
                {
                    response.Append("SCENE_MISMATCH");
                    response.Append(mismatch);
                }
                break;
            case "REQUEST_INPUT":
                // A rejected peer must not drain commands belonging to the accepted scene.
                if (rejectedUpdate)
                {
                    response.Append("ERROR");
                    break;
                }
                //Send all listened for user input that occurred since last request
                VizInput inputResponse;
                lock (inputLock)
                {
                    // An immediate poll may precede the Unity tick that retires the old UI.
                    inputResponse = pendingInputReset != null
                        ? new VizInput
                        {
                            FrameNumber = MessageList.CurrentIndex + 1,
                            KeyInputs = new VizInput.Types.KeyboardInput(),
                            BroadcastSyncSettings = new VizBroadcastSyncSettings()
                        }
                        : vizInputs.GetInputResponseMessage();
                }
                response.Append("VIZARD_INPUT");
                response.Append(inputResponse.ToByteArray());
                break;
            case "REQUEST_IMAGE":
                //Take an image with the requested camera and 
                //stream the image back to Basilisk
                imageRequestStartTime = DateTime.Now;
                var image = RequestImage(request);
                imageTransmitStartTime = DateTime.Now;
                if (image == null || image.Length == 0)
                {
                    // A failure must never look like a valid length and PNG to Basilisk.
                    response.Append("IMAGE_ERROR");
                    response.Append($"Could not fulfill {request[0].ConvertToString()}.");
                    break;
                }
                response.Append(image.Length);
                response.Append(image);
                imageTransmitEndTime = DateTime.Now;
                if (DataManager.SaveFPSMetricsToFile)
                {
                    TimeSpan renderInterval = imageTransmitStartTime - imageRequestStartTime;
                    double renderSeconds = renderInterval.TotalSeconds;
                    TimeSpan transmitInterval = imageTransmitEndTime - imageTransmitStartTime;
                    double timeToTransmit = transmitInterval.TotalSeconds;
                    DataManager.SaveMetrics($"{renderSeconds}, {timeToTransmit}");
                }

                break;
            default:
                response.Append("ERROR");
                break;
        }

        return response;
    }

    /// <summary>
    /// Basilisk sim has requested an image from an instrument camera (cameraID provided)
    /// for the most recent VizMessage received
    /// </summary>
    /// <param name="message">NetMQ image request message</param>
    private byte[] RequestImage(NetMQMessage message)
    {
        if (rejectedUpdate) return null;
        const string prefix = "REQUEST_IMAGE_";
        string command = message[0].ConvertToString();
        if (!command.StartsWith(prefix, StringComparison.Ordinal) ||
            !long.TryParse(command.Substring(prefix.Length), out long id) ||
            id < 0 || MessageList.TimestepsTotal == 0) return null;

        foreach (var camera in MessageList.FirstMessage.Cameras)
            if (camera.CameraID == id) return AtomicImageBuffer.RequestScreenshot(id, stopping.Token);
        return null;
    }

    /// <summary>
    /// Shut down communication and save accumulated VizMessages to file
    /// </summary>
    private void OnDestroy()
    {
        stopping.Cancel();
        stopping.Dispose();
    }

    private void OnApplicationQuit()
    {
        stopping.Cancel();
        if (DataManager.IsLiveSim)
        {
            MessageList.SaveMessages("last_run.bin");

            if (!DataManager.SocketIsReceiveOnly)
            {
                resSocket.Stop();
            }
            else
            {
                if (subSocket != null)
                {
                    subSocket.Stop();
                }
            }

            NetMQConfig.Cleanup();
        }
    }

    private enum UpdateSource { Direct, Broadcast, InitialBroadcastSetup }

    // Both socket callbacks run on a single listener thread. Validate before changing playback
    // state, even if the main thread has not yet finished loading the initial scene.
    private string CheckLiveUpdate(VizMessage frame, UpdateSource source)
    {
        // Subscribers can join on sparse telemetry before the first setup.
        // A direct connection builds its scene from the first packet.
        bool requireSensorSetup = frame.Settings != null || (liveScene == null && source == UpdateSource.Direct);
        string error = LiveSceneCompatibility.CheckState(frame, requireSensorSetup);
        if (liveScene == null) return error ?? LiveSceneCompatibility.CheckInitialCameras(frame);
        if (source != UpdateSource.InitialBroadcastSetup)
        {
            // Sparse telemetry cannot prove that a previously incompatible
            // model or mount has been restored. Bad sample data is transient.
            // A bad sample can also carry an explicit change to the scene.
            string mismatch = liveScene.GetMismatch(frame, out bool structural);
            if (structural) waitingForSetup = true;
            if (error != null || mismatch != null) return error ?? mismatch;
            if (waitingForSetup && frame.Settings == null)
                return "Send a compatible scene setup before resuming telemetry.";
            return null;
        }

        // Before startup the first packet may be sparse. Validate that packet
        // against the complete setup, including every already known mount.
        return error ?? LiveSceneCompatibility.CheckInitialCameras(frame) ??
            new LiveSceneCompatibility(frame).GetMismatch(MessageList.FirstMessage);
    }

    private static T ParsePayload<T>(NetMQFrame payload, MessageParser<T> parser) where T : class, IMessage<T>
    {
        try { return parser.ParseFrom(payload.ToByteArray()); }
        catch (InvalidProtocolBufferException) { return null; }
    }

    private string RejectMalformedUpdate()
    {
        // An undecodable setup cannot authorize sparse updates or requests
        // against the previous scene. Keep the listener available for recovery.
        if (liveScene != null) waitingForSetup = true;
        return RejectUpdate("Malformed SIM_UPDATE envelope or scene payload.");
    }

    private string RejectUpdate(string reason)
    {
        if (!rejectedUpdate) Interlocked.Exchange(ref pendingSceneError, reason);
        rejectedUpdate = true;
        return reason;
    }

    private string AcceptLiveUpdate(VizMessage frame, UpdateSource source = UpdateSource.Direct)
    {
        string mismatch = CheckLiveUpdate(frame, source);
        if (mismatch != null)
        {
            // A broken setup may also change the model or mounts. A later sparse
            // sample cannot establish compatibility, even if its telemetry is valid.
            if (liveScene != null && frame.Settings != null) waitingForSetup = true;
            return RejectUpdate(mismatch);
        }

        rejectedUpdate = false;
        waitingForSetup = false;
        bool restart = MessageList.StartsNewRun(lastAcceptedTime, frame);
        // Clear on the receiver thread, before a sync for the new run can arrive.
        if (restart) MessageList.LatestBroadcastSyncSettings = null;
        MessageList.AddLiveMessage(frame);
        lastAcceptedTime = frame.CurrentTime;
        if (restart && !ReferenceEquals(vizInputs, null))
        {
            lock (inputLock) pendingInputReset = frame.Settings.KeyboardLiveInput;
        }
        liveScene ??= new LiveSceneCompatibility(MessageList.FirstMessage);
        return null;
    }

    private readonly CameraAtmosphereWait atmosphereWait = new CameraAtmosphereWait();
    private VizMessage preparedFrame;
    private AtomicImageBuffer preparedRequest;

    private void FixedUpdate()
    {
        preparedFrame = null;
        preparedRequest = AtomicImageBuffer.Pending;
        if (DataManager.InNoDisplayMode || preparedRequest == null ||
            !VizardGUISettings.AssetLoadingComplete || !DataManager.FirstMessageDisplayed ||
            !atmosphereWait.Ready(Time.realtimeSinceStartupAsDouble)) return;

        // The REQ/REP peer cannot append another frame until we return the PNG.
        // Leave playback selection on the main thread, before this physics step.
        MessageList.CurrentIndex = MessageList.TimestepsTotal - 1;
        preparedFrame = MessageList.CurrentMessage;
    }

    private void LateUpdate()
    {
        // All FixedUpdate poses, physics queries and instrument Update callbacks must
        // belong to this request. A seek or startup rewind requires another tick.
        if (preparedFrame == null || preparedRequest != AtomicImageBuffer.Pending ||
            !VizardGUISettings.AssetLoadingComplete || preparedFrame != MessageList.CurrentMessage) return;

        preparedFrame = null;
        try
        {
            foreach (var camera in MainCameraUtilities.InstrumentCameras)
            {
                if (!camera || !camera.TryGetComponent<InstrumentCameraMethods>(out var instrument) ||
                    !instrument.isActiveAndEnabled || instrument.cameraID != preparedRequest.CameraID) continue;
                if (!instrument.SkyboxReady) return;
                preparedRequest.Complete(instrument.CaptureImageFromOutputTexture(false));
                return;
            }
        }
        catch (Exception error)
        {
            Debug.LogException(error);
        }
        preparedRequest.Complete(null);
    }

    // Unity UI calls belong on the main thread. Keep early errors until the scene console exists.
    internal void Update()
    {
        lock (inputLock)
        {
            if (pendingInputReset is { } reset && vizInputs && vizInputs.eventDialogManager)
            {
                vizInputs.StartRun(MessageList.LatestRunStart, DataManager.SocketIsReceiveOnly ? "" : reset);
                pendingInputReset = null;
            }
        }
        if (Volatile.Read(ref pendingSceneError) == null ||
            (!DataManager.InNoDisplayMode && VizardGUISettings.ConsoleLog == null)) return;

        string reason = Interlocked.Exchange(ref pendingSceneError, null);
        VizardGUISettings.UpdateErrorMessages(
            $"Incompatible live scene. {reason} Update rejected. Restart Vizard to load this scene.", true);
    }

    /// <summary>
    /// Handles receiving subscribed to messages from Basilisk in receive-only communication
    /// </summary>
    /// <param name="message">NetMQ SIM_UPDATE message</param>
    internal void ReceiveVizMessageSubSocket(NetMQMessage message)
    {
        if (message.FrameCount == 0) return;
        string messageTopicReceived = message[0].ConvertToString();
        //If receiving a VizMessage protobuffer message:
        if (messageTopicReceived == "SIM_UPDATE")
        {
            var vizMessage = message.FrameCount == 2 ? ParsePayload(message[1], VizMessage.Parser) : null;
            if (vizMessage == null)
            {
                RejectMalformedUpdate();
                return;
            }
            // After a mismatch, wait for the next periodic settings frame. A partial
            // update may omit the parent or model that made the scene incompatible.
            if (rejectedUpdate && vizMessage.Settings == null) return;
            if (vizMessage.Settings == null)
            {
                AcceptLiveUpdate(vizMessage, UpdateSource.Broadcast);
                return;
            }

            // A settings packet must either finish validation and bind before startup
            // expires, or be checked against the scene that loaded without settings.
            lock (MessageList.BroadcastSettingsLock)
            {
                bool waiting = !MessageList.SettingsMessageReceived && !MessageList.BroadcastSettingsExpired;
                var source = waiting ? UpdateSource.InitialBroadcastSetup : UpdateSource.Broadcast;
                if (AcceptLiveUpdate(vizMessage, source) == null && waiting)
                {
                    MessageList.AddSettingsMessageToFirstMessage(vizMessage);
                    liveScene = new LiveSceneCompatibility(MessageList.FirstMessage);
                }
            }
        }
        //If receiving settings that should be applied to keep broadcast viewers in-sync with the
        //current Vizard view settings of the instructor
        else if (messageTopicReceived == "SYNC_SETTINGS" && !rejectedUpdate)
        {
            if (message.FrameCount != 2) return;
            var syncSettings = ParsePayload(message[1], VizBroadcastSyncSettings.Parser);
            if (syncSettings == null) return;
            MessageList.LatestBroadcastSyncSettings = syncSettings;
        }
    }
}