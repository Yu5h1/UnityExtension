# Unity Tween 與逐格播放驗證紀錄

```text
Unity 補間與動畫
├─ Core Tween → Unity Runtime DLL → Motion 的 TweenFade
└─ 逐格播放 → common 的 FrameStepResolver → 材質 driver／Animation 的 SpriteFramePlayer
```

本紀錄收錄 2026-11-17 的定向驗證。進度與依賴見 [Motion 系統重構卡片](http://127.0.0.1:8001/?scope=unity-extension&pin=motion-system)。

## Core Tween 與 TweenFade

| 驗證輸入 | 版本與位置 |
| --- | --- |
| Core 純量 Tween 來源 | DotNet `f93de8d`，依 [Core runner 驗收紀錄](../../../DotNet/Documentation/Motion/Tween.md) 接入 `Tween`、`ReferenceRunner`、`Easing`。 |
| Unity Runtime 建置 | Unity Core 本機提交 `b0bf64e`，`Release`／`netstandard2.1`，以 Unity `6000.6.0f1` 為參考。提交版使用 Unity Core `1ab9009` 的 Timer 來源。 |
| Unity 套件交付 | UnityExtension `0705518`。套件 `Yu5h1Lib.Runtime.dll` 的 SHA-256 為 `05BAD55605B8D3967589832C0B0BABC036C4239C8585B9915CE80140E060D783`。 |
| 測試宿主 | Unity `6000.6.0f1` 隔離專案，載入 `com.yu5h1.motion` 和 `com.yu5h1.library`。Play Mode 中核對實際載入的 DLL 路徑與雜湊。 |

公開入口檢查用 `Tween.Create` 建立純量 handle，呼叫 `Play()`、以 `ReferenceRunner.Tick(0.5)` 推進到中點，再呼叫 `Stop()`。`TweenFade` 驗證 `CanvasGroup.alpha` 從 `0.2` 播到 `0.4` 後暫停 12 幀，續播到 `0.8`，沿同一時間軸反播回 `0.2`。停用重啟，以及 `Time.timeScale = 0` 下的縮放與非縮放時鐘也通過。

本機原始紀錄為 `bin/Validation/MotionTweenCommit/Release/Logs/20261117-023158-PlayMode.log`。正式驗收項目見 [Core 接入清單](../checklists/item-motion-system-todo-1.checklist)。DOTween runner 的共享案例另由 [DOTween 重播清單](../checklists/item-motion-system-todo-3.checklist) 驗收。

## KFC 逐格播放樣本

UnityExtension `953c149` 交付 `FrameStepResolver` 的經過時間入口、`MaterialController.SetFrame(int)` 與兩個材質 driver，以及 Animation 的 `SpriteFramePlayer`。驗證使用 KFC 的 Unity `6000.6.0f1` batch mode，在 `Assets/Test/SpriteFramePlayback/Simple.unity` 進入 Play Mode。樣本以合成影格驗證共用元件，正式場景、Prefab 與舊接線的驗收條件見 [遷移計畫](TweenBehaviour-Migration-Plan.md#kfc-消費端與驗收條件)。

| 驗證項目 | 觀察結果 |
| --- | --- |
| 影格索引 | 經過秒數可選出對應影格並在末格後回到首格。 |
| 材質序列與 Sheet | 貼圖序列寫入兩個材質。Sheet 更新 UV 並保留原貼圖。手動指定後，自動更新繼續沿時間軸取樣。 |
| Sprite 與 UnityEvent | 場景儲存的 `SetSprite(1)` 可選取 `SpriteRenderer` 的指定影格。播放中、暫停時和停止時的手動換格皆保留原狀態與時間軸位置。 |
| Loading | `Time.timeScale = 0` 時，`Image` 依序播放六張 Sprite 並循環。縮放時鐘的 Sprite 在同一期間維持原格。停用後停止更新，重新啟用從首格開始。 |

該輪暫時從工作區載入 Motion `0.1.0`，提供 Combat-Aesthetics 的 `BoneChainComponent`。結束後以 SHA-256 核對 KFC 的 `manifest.json` 與 `packages-lock.json` 已還原。固定 Motion 套件相依的工作由 [Combat-Aesthetics 次級動畫卡片](http://127.0.0.1:8001/?scope=combat-aesthetic&pin=secondary-motion) 追蹤。

本機原始紀錄為 `bin/Validation/KFCSpriteFrames/Debug/Logs/20261117-115325-KFC.log`，以 `KFC SPRITE FRAMES ALL PASS` 為該輪結束標記。
