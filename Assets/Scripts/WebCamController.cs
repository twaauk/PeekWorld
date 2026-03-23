// This software is released under the CC0 1.0 Universal license.
// https://creativecommons.org/publicdomain/zero/1.0/deed.en
using Cysharp.Threading.Tasks;
using System;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_ANDROID
using UnityEngine.Android;
#elif UNITY_IOS
using UnityEngine.iOS;
#endif

/// <summary> カメラ入力 </summary>
public class WebCamController : MonoBehaviour
{
    /// <summary> デバッグ用のカメラ映像表示 </summary>
    [SerializeField]
    private RawImage debugDisplay;
    /// <summary> 入力テクスチャの幅 </summary>
    [SerializeField]
    private int requestedWidth = 640;
    /// <summary> 入力テクスチャの高さ </summary>
    [SerializeField]
    private int requestedHeight = 480;
    [SerializeField]
    private int fps = 30;

    private WebCamTexture webCamTexture;

    public Texture CurrentTexture => webCamTexture;
    public bool IsPlaying
        => webCamTexture != null && webCamTexture.isPlaying;

    private const int MinTextureWidth = 16;

    public async UniTask<bool> StartCamera(
        Action onComplete = null,
        CancellationToken cancellationToken = default)
    {
#if UNITY_ANDROID || UNITY_IOS
        if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
        {
            Permission.RequestUserPermission(Permission.Camera);
            // ダイアログへの応答を待つための待機処理（簡易版）
            await UniTask.WaitUntil(
                ()
                => Permission.HasUserAuthorizedPermission(Permission.Camera));
        }
#endif
        if (WebCamTexture.devices.Length == 0)
        {
            Debug.LogError("カメラが見つかりません");
            return false;
        }

        webCamTexture
            = new WebCamTexture(
                GetFrontCameraName(),
                requestedWidth,
                requestedHeight,
                fps);
        webCamTexture.Play();

        await UniTask.WaitUntil(
            () => webCamTexture.width >= MinTextureWidth,
            cancellationToken: cancellationToken);
        if (cancellationToken.IsCancellationRequested)
        {
            webCamTexture.Stop();
            return false;
        }

        if (debugDisplay != null)
        {
            debugDisplay.texture = webCamTexture;
            debugDisplay.rectTransform.localScale
                = new Vector3(
                    1.0f,
                    webCamTexture.videoVerticallyMirrored ? -1.0f : 1.0f,
                    1.0f);
        }

        onComplete?.Invoke();

        return true;
    }

    public void StopCamera()
    {
        if (webCamTexture != null) webCamTexture.Stop();
    }

    public bool IsReady()
    {
        if (IsPlaying == false) { return false; }
        if (CurrentTexture == null) { return false; }

        if (CurrentTexture.width < MinTextureWidth) { return false; }

        return true;
    }

    private string GetFrontCameraName()
    {
        string frontCamName = "";
        foreach (var device in WebCamTexture.devices)
        {
            if (device.isFrontFacing)
            {
                frontCamName = device.name;
                break;
            }
        }

        if (string.IsNullOrEmpty(frontCamName))
        {
            frontCamName = WebCamTexture.devices[0].name;
        }
        return frontCamName;
    }
}