// This software is released under the CC0 1.0 Universal license.
// https://creativecommons.org/publicdomain/zero/1.0/deed.en
using Mediapipe;
using UniRx;
using UnityEngine;

/// <summary> 顔の位置でカメラを動かすモジュール </summary>
/// <remarks
/// - FaceMeshCoreから顔のランドマークの推論結果を受け取る
/// - 顔のランドマークより、目の中心の位置を計算する
/// - 目の中心の位置の変化量に応じて、カメラを回転させる
/// </remarks>
public class Peeker : MonoBehaviour
{
    /// <summary> 動かすカメラ </summary>
    [SerializeField]
    private Camera targetCamera;
    /// <summary> 回転の原点 </summary>
    [SerializeField]
    private Vector3 centerTargetPos = Vector3.zero;

    /// <summary> 顔の検知をするモジュール </summary>
    [SerializeField]
    private FaceMeshCore faceMeshCore;

    /// <summary> 回転範囲([degrees]) </summary>
    [SerializeField]
    private Vector2 moveRotationAngle = new Vector2(60.0f, 60.0f);

    /// <summary> 移動速度 </summary>
    [SerializeField]
    private float smoothSpeed = 10f;

    private Vector3? defaultCameraPos;
    private Vector2? initialEyeCenter;

    private const int LandmarkCount = 468;
    private const int LeftEyeLandmarkIndex = 133;
    private const int RightEyeLandmarkIndex = 362;

    void Start()
    {
        Observable.EveryUpdate()
            .Subscribe(_ => UpdateCameraParallax())
            .AddTo(this);
    }

    private void UpdateCameraParallax()
    {
        if (faceMeshCore == null) { return; }

        var landmarks = faceMeshCore.LatestLandmarks;

        if (landmarks == null) { return; }
        if (landmarks.Landmark.Count < LandmarkCount) { return; }

        if (targetCamera == null) { return; }
        if (!defaultCameraPos.HasValue)
        {
            defaultCameraPos = targetCamera.transform.position;
        }

        var currentBasePos = GetBasePosition(landmarks);

        if (!initialEyeCenter.HasValue)
        {
            initialEyeCenter = currentBasePos;
            return;
        }

        var targetPos = GetTargetCameraPos(currentBasePos);

        UpdateCameraPos(targetPos);
    }

    private Vector2 GetBasePosition(NormalizedLandmarkList landmarks)
    {
        var leftEyeInner = landmarks.Landmark[LeftEyeLandmarkIndex];
        var rightEyeInner = landmarks.Landmark[RightEyeLandmarkIndex];
        float x = (leftEyeInner.X + rightEyeInner.X) / 2.0f;
        float y = (leftEyeInner.Y + rightEyeInner.Y) / 2.0f;

        return new Vector2(x, y);
    }

    private Vector3 GetTargetCameraPos(Vector2 currentBasePos)
    {
        var diff = currentBasePos - initialEyeCenter.Value;

        float yaw = diff.x * moveRotationAngle.x;
        float pitch = -diff.y * moveRotationAngle.y;
        Quaternion rotation = Quaternion.Euler(pitch, yaw, 0);

        Vector3 dir = defaultCameraPos.Value - centerTargetPos;
        Vector3 targetPos = centerTargetPos + (rotation * dir);
        return targetPos;
    }

    private void UpdateCameraPos(Vector3 targetPos)
    {
        targetCamera.transform.position = Vector3.Lerp(
            targetCamera.transform.position,
            targetPos,
            Time.deltaTime * smoothSpeed);

        targetCamera.transform.LookAt(centerTargetPos);
    }
}