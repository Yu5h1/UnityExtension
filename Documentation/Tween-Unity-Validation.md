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

2027-01-01（UTC）獨立覆核上述建置。從清單建立提交 `3c689dd` 比對，兩條驗收條件相同。`CoreBuild/obj` 的 PDB 識別碼與 DLL 相符，含 DotNet `f93de8d` 這三份來源的 SHA-256。該 DLL、`0705518` 的套件、隔離宿主 `LocalPackages/Core/Runtime` 的副本及 Play Mode 日誌的載入雜湊一致。`Assets/Editor/TweenFadePlayModeProbe.cs` 在進入 Play Mode 後核對三個型別來自同一組件、執行上述公開操作，日誌以 `TWEEN FADE PROBE PASS` 確認。此次覆核沿用原始執行證據，未啟動 Unity。後續 DLL 的驗證另見 [DOTween 實作紀錄](../Packages/Plugins/DOTween/Documentation/Motion/Tween.md)。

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

## KFC 計時與 Tween 接線

2026-11-17 在 KFC 的 `Assets/Test/SpriteFramePlayback/Simple.unity` 以 Unity `6000.6.0f1` 進入 Play Mode。測試於執行時建立 UnityEvent 接線，讓單次 Timer 完成時呼叫 `RepeaterObject.Resolve()`，每次成功計次重新啟動 Timer，並讓 `TweenFade` 從起點播放。Motion 版本為本機 `0.1.0`，實際載入的 Core 為含單輪 Wait 綁定的工作區 DLL（SHA-256 `78D57EABEBCD907612C08A1BF399180EFD31EA9BDC8024312CCD2E8FE01AC8CC`）。測完以 SHA-256 核對 KFC 的 manifest 與 lockfile 已還原。

| 驗證項目 | 觀察結果 |
| --- | --- |
| 三輪與事件順序 | `Repeater.count = 2` 時，前兩輪各重啟一次。第二次重啟後發出次數用完的通知，接著第三輪跑完並停止。 |
| 舊 Wait | 第一輪的 Wait 在第二輪開始後結束等待，呼叫 `Reset()` 後第二輪的計時位置維持原值。 |
| 時鐘與播放 | `Time.timeScale = 0` 時縮放 Timer 保持原位置。恢復後 Timer 正常觸發淡入。反播回到起點時，Repeater 的重啟次數維持為二。 |
| KFC Sprite 特效 | `FX_SpriteRendererReceiver` 每次啟動 Timer 後取得新的 Wait。以實際特效協程重啟計時，只有新一輪等滿後觸發一次完成回呼。 |

本機原始紀錄為 `bin/Validation/KFCTimerTween/Debug/Logs/20261117-123936-KFC.log`，以 `KFC TIMER TWEEN ALL PASS` 為該輪結束標記。既有淡入 Prefab 仍待場景驗收。
