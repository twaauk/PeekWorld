// This software is released under the CC0 1.0 Universal license.
// https://creativecommons.org/publicdomain/zero/1.0/deed.en
using Cysharp.Threading.Tasks;
using Mediapipe;
using Mediapipe.Unity;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;
using Unity.Collections;
using UniRx;

/// <summary>
/// 顔ランドマークの推論を担当するコアクラス
/// </summary>
/// <remarks>
/// 実際行なっていることは以下の通り
/// - WebCamControllerからカメラ画像を受け取る
/// - カメラ画像をMediaPipeのグラフに入力する
/// - MediaPipeのグラフから顔ランドマークの推論結果を受け取る
/// - 推論結果をプロパティに保存し、外部から参照できるようにする
/// </remarks>
public class FaceMeshCore : MonoBehaviour
{
    /// <summary> 利用出来るWebCamのコントローラー </summary>
    [SerializeField]
    private WebCamController webCamController = null;
    /// <summary> 推論に使用するグラフの設定ファイル (pbtxt) </summary>
    [SerializeField]
    private TextAsset graphConfig = null;

    private CalculatorGraph graph = null;
    private GCHandle graphHandle = default;
    private NormalizedLandmarkList latestLandmarks = null;
    private readonly object latestLandmarksLock
        = new object();

    private State state = State.NotInitialized;

    private CameraFrameData currentFrameData = null;

    private float lastUpdateTime = 0.0f;

    /// <summary> 顔のランドマークの推論用モデルファイル </summary>
    private const string FaceLandmarkModelPath
        = "mediapipe/modules/face_landmark/face_landmark.tflite";
    /// <summary> 顔の検知用モデルファイル </summary>
    private const string FaceDetectionShortRangeModelPath
        = "mediapipe/modules/face_detection/face_detection_short_range.tflite";

    /// <summary> カメラ画像をMediaPipeに入力するストリームの名前 </summary>
    private const string CameraInputStreamName = "input_video";
    /// <summary>
    /// MediaPipeによって顔検知→顔ランドマークの推論が行なわれた結果を受け取るストリームの名前
    /// </summary>
    private const string ResultStreamName = "multi_face_landmarks";

    public NormalizedLandmarkList LatestLandmarks
    {
        get
        {
            lock (latestLandmarksLock)
            {
                return latestLandmarks;
            }
        }
    }

    private enum State
    {
        NotInitialized,
        WaitingForCamera,
        /// <summary> カメラ画像をMediaPipeに入力し、顔認識を開始させる </summary>
        SendCameraFrameToGraph,
        /// <summary> MediaPipeのグラフから顔認識の結果が出力されるのを待っている </summary>
        WaitingForGraphOutput,
        /// <summary>
        /// カメラ画像を渡したバッファを解放(メインスレッドにする為独立したStateに)
        /// </summary>
        CleanupCameraFrameData,
    }

    private sealed class CameraFrameData : IDisposable
    {
        public NativeArray<byte> buffer;

        public CameraFrameData(WebCamTexture texture)
        {
            var width = texture.width;
            var height = texture.height;
            var pixels = texture.GetPixels32();

            buffer
                = new NativeArray<byte>(
                    pixels.Length * 3,
                    Allocator.Persistent);

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var srcIdx = (height - 1 - y) * width + x;
                    var dstIdx = (y * width + x) * 3;

                    buffer[dstIdx] = pixels[srcIdx].r;
                    buffer[dstIdx + 1] = pixels[srcIdx].g;
                    buffer[dstIdx + 2] = pixels[srcIdx].b;
                }
            }
        }

        public void Dispose()
        {
            buffer.Dispose();
        }
    }

    private void Initialize()
    {
        SetAssetPaths();
        state = State.WaitingForCamera;
        webCamController.StartCamera(
            OnReadyCamera,
            this.GetCancellationTokenOnDestroy()
        ).Forget();
    }
   
    private void OnReadyCamera()
    {
        if (state != State.WaitingForCamera) { return; }
        SetupGraph();
        state = State.SendCameraFrameToGraph;
    }

    private void SetAssetPaths()
    {
        var streamingAssetsPath
            = Application.streamingAssetsPath;

        ResourceUtil.EnableCustomResolver();
        ResourceUtil.SetAssetPath(
            FaceLandmarkModelPath,
            System.IO.Path.Combine(streamingAssetsPath, FaceLandmarkModelPath)
        );
        ResourceUtil.SetAssetPath(
            FaceDetectionShortRangeModelPath,
            System.IO.Path.Combine(streamingAssetsPath, FaceDetectionShortRangeModelPath)
        );
    }

    private void SetupGraph()
    {
        graph
            = new CalculatorGraph(graphConfig.text);
        graph.ObserveOutputStream<List<NormalizedLandmarkList>>(
            ResultStreamName,
            OnFaceLandmarksOutput,
            out graphHandle);
        graph.StartRun();
    }

    private void SendCameraFrameToGraph()
    {
        if (IsCameraReady() == false) { return; }
        var texture
            = webCamController.CurrentTexture as WebCamTexture;

        currentFrameData = new CameraFrameData(texture);
        using (var imageFrame = new ImageFrame(ImageFormat.Types.Format.Srgb, texture.width, texture.height, texture.width * 3, currentFrameData.buffer))
        {
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() * 1000;
            using (var inPacket = Mediapipe.Packet.CreateImageFrameAt(imageFrame, timestamp))
            {
                graph.AddPacketToInputStream(CameraInputStreamName, inPacket);

                lastUpdateTime = Time.time;
                state = State.WaitingForGraphOutput;
            }
        }
    }
    
    private void OnFaceLandmarksOutput(
        Packet<List<NormalizedLandmarkList>> outPacket)
    {
        if (state != State.WaitingForGraphOutput) { return; }
        StoreLandmarks(outPacket);
        state = State.CleanupCameraFrameData;
    }

    private void StoreLandmarks(
        Packet<List<NormalizedLandmarkList>> outPacket)
    {
        var landmarksList = outPacket.Get(NormalizedLandmarkList.Parser);
        if (landmarksList != null && landmarksList.Count > 0)
        {
            lock (latestLandmarksLock)
            {
                latestLandmarks = landmarksList[0];
            }
        }
    }

    private void Timeout()
    {
        state = State.CleanupCameraFrameData;
    }

    private void CleanupCameraFrameData()
    {
        ReleaseCameraFrame();
        state = State.SendCameraFrameToGraph;
    }


    private void ReleaseCameraFrame()
    {
        currentFrameData.Dispose();
        currentFrameData = null;
    }

    private bool IsCameraReady()
    {
        if (webCamController == null) { return false; }

        if (webCamController.IsReady() == false) { return false; }
        return true;
    }

    void Start()
    {
        Initialize();
        Observable.EveryUpdate()
            .Where(_ =>
                state == State.WaitingForGraphOutput
                && (Time.time - lastUpdateTime > 1.0f))
            .Subscribe(_ => Timeout())
            .AddTo(this);
        Observable.EveryUpdate()
            .Where(_ => state == State.CleanupCameraFrameData)
            .Subscribe(_ => CleanupCameraFrameData())
            .AddTo(this);
        Observable.EveryUpdate()
            .Where(_ => state == State.SendCameraFrameToGraph)
            .Subscribe(_ => SendCameraFrameToGraph())
            .AddTo(this);
    }

    void OnDestroy()
    {
        if (graph != null)
        {
            graph.CloseAllPacketSources();
            graph.WaitUntilDone();
            graph.Dispose();
        }
        if (graphHandle.IsAllocated)
        {
            graphHandle.Free();
        }
        webCamController?.StopCamera();
    }
}