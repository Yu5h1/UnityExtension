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

## 預設值（暫定，待實機調整）

| 選項 | 預設 |
|---|---|
| `ListenAddress` | `0.0.0.0` |
| `MaxClients` | 1（連主機共 2 名玩家） |
| `ConnectAttemptMilliseconds` × `ConnectAttempts` | 1000 × 5 |
| `HeartbeatMilliseconds`／`DisconnectTimeoutMilliseconds` | 500／5000 |
| `MaxMessageSize` | 65536 |
