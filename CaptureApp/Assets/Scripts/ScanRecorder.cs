using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using TerrainX.Protocol;
using UnityEngine;
using UnityEngine.XR.ARCore;
using UnityEngine.XR.ARFoundation;

/// <summary>
/// "Cave mode": saves a scan and a camera video on the phone when there is no network,
/// and sends the saved scan later.
/// </summary>
public class ScanRecorder : MonoBehaviour
{
    const string ScanName = "scan.txrec";

    FileStream file;
    bool videoRunning;
    Thread upload;
    volatile bool cancelUpload;
    volatile string uploadStatus;
    int frames;
    string videoNote = "";

    public bool IsRecording => file != null;
    public bool IsUploading => upload != null && upload.IsAlive;
    public string Status { get; private set; } = "";
    public string Detail => IsRecording ? $"RECORDING: {frames} frames, {videoNote}" : uploadStatus ?? Status;

    string Root => Path.Combine(Application.persistentDataPath, "recordings");

    /// <summary>Forgets the last finished recording or upload message.</summary>
    public void ClearMessage()
    {
        if (IsUploading) return;
        uploadStatus = null;
        Status = "";
    }

    public void StartRecording()
    {
        if (IsRecording || IsUploading) return;
        try
        {
            string folder = Path.Combine(Root, DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(folder);
            file = new FileStream(Path.Combine(folder, ScanName), FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20);
            frames = 0;
            uploadStatus = null;
            videoRunning = StartVideo(Path.Combine(folder, "video.mp4"));
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            Status = "Cannot record: " + e.Message;
        }
    }

    /// <summary>Each record is a 2-byte little-endian length followed by one packet.</summary>
    public void Write(List<byte[]> packets)
    {
        if (!IsRecording) return;
        try
        {
            foreach (byte[] packet in packets)
            {
                file.WriteByte((byte)packet.Length);
                file.WriteByte((byte)(packet.Length >> 8));
                file.Write(packet, 0, packet.Length);
            }
            frames++;
        }
        catch (IOException e)
        {
            StopRecording();
            Status = "Recording stopped: " + e.Message;
        }
    }

    public void StopRecording()
    {
        if (!IsRecording) return;
        if (videoRunning) StopVideo();
        videoRunning = false;
        file.Dispose();
        file = null;
        Status = $"Saved {frames} frames on the phone.";
    }

    // ARCore records the camera feed to an MP4 while it keeps tracking.
    bool StartVideo(string path)
    {
        try
        {
            var session = FindAnyObjectByType<ARSession>();
            if (session == null || !(session.subsystem is ARCoreSessionSubsystem arcore))
            {
                videoNote = "no video (ARCore unavailable)";
                return false;
            }
            using (var config = new ArRecordingConfig(arcore.session))
            {
                config.SetMp4DatasetFilePath(arcore.session, path);
                config.SetRecordingRotation(arcore.session, 90); // portrait
                config.SetAutoStopOnPause(arcore.session, true);
                ArStatus result = arcore.StartRecording(config);
                videoNote = result == ArStatus.Success ? "video on" : "no video: " + result;
                return result == ArStatus.Success;
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            videoNote = "no video: " + e.GetType().Name;
            return false;
        }
    }

    void StopVideo()
    {
        var session = FindAnyObjectByType<ARSession>();
        if (session != null && session.subsystem is ARCoreSessionSubsystem arcore)
            Debug.Log("TXREC video stop: " + arcore.StopRecording());
    }

    string LatestScan() => !Directory.Exists(Root) ? null : Directory.GetDirectories(Root)
        .OrderByDescending(folder => folder, StringComparer.Ordinal)
        .Select(folder => Path.Combine(folder, ScanName))
        .FirstOrDefault(path => File.Exists(path) && new FileInfo(path).Length > 0);

    public void Upload(IPAddress address, int port)
    {
        if (IsRecording || IsUploading) return;
        string path = LatestScan();
        if (path == null)
        {
            uploadStatus = "No saved scan yet.";
            return;
        }
        cancelUpload = false;
        uploadStatus = "Sending saved scan...";
        upload = new Thread(() => Send(path, new IPEndPoint(address, port))) { IsBackground = true };
        upload.Start();
    }

    public void CancelUpload()
    {
        cancelUpload = true;
        upload?.Join(500);
    }

    // Replays the file at its recorded pace, under a new session id so the viewer starts a new map.
    void Send(string path, IPEndPoint target)
    {
        try
        {
            using var input = new BinaryReader(File.OpenRead(path));
            using var socket = new UdpClient();
            byte[] session = Guid.NewGuid().ToByteArray();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            ulong first = 0, last = 0;
            long skipped = 0;
            int sent = 0;
            long total = input.BaseStream.Length;

            while (!cancelUpload && input.BaseStream.Position + 2 <= total)
            {
                int length = input.ReadUInt16();
                byte[] packet = input.ReadBytes(length);
                if (packet.Length != length || length < PointPacket.HeaderSize || length > PointPacket.MaxPacketSize) break;

                ulong time = BitConverter.ToUInt64(packet, 16);
                if (sent == 0) first = last = time;
                if (time > last + 1_000_000) skipped += (long)(time - last) - 100_000; // shorten pauses
                last = time;
                long wait = ((long)(time - first) - skipped) / 1000 - clock.ElapsedMilliseconds;
                if (wait > 0) Thread.Sleep((int)Math.Min(wait, 1000));

                Array.Copy(session, 0, packet, 4, 4);
                socket.Send(packet, packet.Length, target);
                if (++sent % 8 == 0) Thread.Sleep(3);
                if (sent % 64 == 0) uploadStatus = $"Sending saved scan: {100 * input.BaseStream.Position / total}%";
            }
            uploadStatus = cancelUpload ? "Sending cancelled." : $"Sent saved scan ({sent} packets).";
        }
        catch (Exception e) when (e is IOException || e is SocketException)
        {
            uploadStatus = "Sending failed: " + e.Message;
        }
    }

    void OnDestroy()
    {
        StopRecording();
        CancelUpload();
    }
}
