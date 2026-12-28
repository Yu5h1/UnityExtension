# Yu5h1Lib.UnityTransport

以 Unity Transport 實作 `com.yu5h1.common` 的 `ICommandTransport`：直接用 `IP:Port` 開房與加入、可靠與不可靠兩個通道（都可傳超過單一封包的訊息）、版本與人數檢查，以及讓客戶端跟上主機 Tick 的 `SynchronizedNetworkClock`。不含遊戲規則，不使用 Relay 或任何線上服務。

## 安裝

在專案的 `Packages/manifest.json` 加入：

```json
"com.yu5h1.unitytransport": "file:C:/Users/Yu5h1/Dev/Yu5h1Lib/Unity/UnityExtension/Packages/UnityTransport"
```

依賴 `com.yu5h1.common` 與 `com.unity.transport` 6.6.0（Unity 6000.6 內建）。

## 用法

```csharp
var clock = new SynchronizedNetworkClock(Time.fixedDeltaTime);
var options = new UnityCommandTransportOptions(protocolVersion);
var transport = new UnityCommandTransport(options, clock);

transport.StartHost(7777);                 // 主機
transport.Connect("192.168.1.10", 7777);   // 客戶端

void FixedUpdate()
{
    clock.Advance();    // 每個固定步一次
    transport.Poll();   // 收送與事件都在這裡；戰鬥的 Host.Step／Client.Step 內部已呼叫
}
```

- 對方在 `PeerConnected` 之後才能傳訊息。客戶端要先完成時鐘同步（約 0.1 秒）才會觸發。
- `Shutdown()` 讓對方收到主動離開；本端不觸發事件。網域重載、離開 Play Mode 與結束程式時會自動關閉。
- `PeerDisconnected` 的原因：主機主動離開 `HostLeftGracefully`、客戶端主動離開（主機端收到）`LocalShutdown`、沒有回應 `ConnectionTimedOut`、版本不符 `VersionMismatch`、人數已滿 `HostFull`。
- `Advance()` 要照真實時間的固定頻率呼叫。`Time.timeScale` 改變會讓主機的 Tick 速度改變，客戶端只能靠後續往返追上。
- 主機停頓後，`CatchUpSeconds` 以內由使用端自己補跑，也就是在同一刻多呼叫幾次 `Advance()`；在 Unity 裡由引擎補，這個值要和 `Time.maximumDeltaTime` 相同。補跑的第一步起，`DueTick` 就是補完後會到的那一步，回覆客戶端對時也用它，所以客戶端時鐘不必停下來等。
- 兩次 `Advance()` 相隔超過 `StallThresholdSeconds` 而且補不完時，多出來的部分直接跳過，並觸發 `HostStalled` 告知跳過幾步。相隔不超過 `CatchUpSeconds` 時不跳過任何一步。停頓超過 `DisconnectTimeoutMilliseconds` 仍可能斷線。
- 主機上遲遲沒完成握手的連線，超過 `HandshakeTimeoutMilliseconds` 就以 `Reject` 收回座位，不觸發事件。
- 某個對象待送的可靠資料超過 `MaxReliableBacklogBytes`（通常是它不再確認），下一次 `Poll` 將它斷線，原因為 `ConnectionTimedOut`。
- 主機在最後一個連線離開後，下一次 `Poll` 換一個新的 socket，連接埠不變，不觸發事件。原因是 Unity Transport 6.6.0 的缺陷：`UDPNetworkInterface.ReceiveJob` 遇到失敗的接收完成就跳過，不歸還那塊接收緩衝區；Windows 對「送往已關閉連接埠」的每個封包回報一次接收失敗。累積到 `receiveQueueCapacity`（512）後主機收不到任何封包。對方沒有道別就消失（程序被結束）時最容易發生。
- 換 socket 時連接埠被別的程式占走，主機的 `IsConnected` 變成 false，之後的 `Poll` 每秒重試一次直到成功或 `Shutdown()`。等待期間 Unity Transport 每次重試都會記一筆綁定失敗的錯誤 log。
- 客戶端的 socket 也在監聽，只收自己發起的那條連線，其他連進來的一律斷開。原因是 Unity Transport 6.6.0 的缺陷：`SimpleConnectionLayer` 在收到主機的接受回覆前先收到任何封包（接受回覆遺失或被超車）時，把這條連線當成外來的；未監聽的 driver 下一次更新就把它關掉。
- 限制：上一位的離開與新連線落在同一次 `Poll` 時，座位照常釋放，但離開原因一律回報 `ConnectionTimedOut`（即使對方是正常離開）；若上一位仍有未確認的資料，Unity Transport 會連新連線一起中斷，加入方收到 `ConnectionTimedOut`，再加入一次即可。
- 限制：玩家在主機停頓期間突然消失時，主機恢復後仍會算完一次逾時才讓出座位，這段期間加入回 `HostFull`。
- 主動離開時，除了 Unity Transport 只送一次的告別封包，另外連送三份 `Leaving`（不等待、不重試），收到任一份就視為主動離開。四個封包全部遺失時，主機仍要算完 `DisconnectTimeoutMilliseconds` 才讓出座位（原因回報 `ConnectionTimedOut`），這段期間再加入回 `HostFull`。
- 限制：`MaxClients` 大於 1 時，只要還有人連著就不換 socket，這段期間離開的人用掉的緩衝區要等全部離開後才收回。

## 預設值（暫定，待實機調整）

| 選項 | 預設 |
|---|---|
| `ListenAddress` | `0.0.0.0` |
| `MaxClients` | 1（連主機共 2 名玩家） |
| `ConnectAttemptMilliseconds` × `ConnectAttempts` | 1000 × 5 |
| `HeartbeatMilliseconds`／`DisconnectTimeoutMilliseconds` | 500／5000 |
| `MaxMessageSize` | 65536 |
| `HandshakeTimeoutMilliseconds` | 5000 |
| `MaxReliableBacklogBytes` | 262144 |
| 時鐘的 `StallThresholdSeconds`／`CatchUpSeconds` | 0.5／0 |
