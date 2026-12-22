# Agent Session Tracker

![C#](https://img.shields.io/badge/C%23-512BD4?style=flat-square&logo=dotnet&logoColor=white) ![.NET Framework 4.8](https://img.shields.io/badge/.NET_Framework-4.8-512BD4?style=flat-square) ![WPF / MVVM](https://img.shields.io/badge/WPF-MVVM-0078D4?style=flat-square) ![Tests](https://img.shields.io/badge/MSTest-109_Passing-16A34A?style=flat-square) ![Build](https://img.shields.io/badge/Build-0_Warnings-16A34A?style=flat-square) ![Agent Trace](https://img.shields.io/badge/Agent_Trace-JSONL_v1-7C3AED?style=flat-square) ![Database](https://img.shields.io/badge/External_DB-Zero-0F766E?style=flat-square) ![License](https://img.shields.io/badge/License-MIT-475569?style=flat-square)

以 C#、.NET Framework 4.8 與 WPF / MVVM 實作的本機 **AI-Agent 開發歷程追蹤工具**。透過 opt-in Codex Hooks 自動蒐集開始、結束、中斷與子代理事件，並整合唯讀 Git 歷史匯入與 JSON 備份還原，在單一桌面介面清楚呈現「專案 → 任務 → 主／子 Agent 工作階段（`ParentRunId` / `ConversationId`）→ 分支與 Commit」的完整可追溯脈絡。

## 核心工程與可靠性設計

- **Hooks 自動記錄 5 類執行事件**：內建 opt-in `.codex/hooks.json` 追蹤 `UserPromptSubmit`、`Stop`、`Interrupt`、`SubagentStart`、`SubagentStop`，自動將主／子 Agent 執行關聯與 Git 版本資訊寫入公開格式 [AGENT_TRACE_SCHEMA.md](AGENT_TRACE_SCHEMA.md)（JSONL v1）。
- **O(1) 常數時間容錯收據與崩潰安全寫入**：Emitter 在 JSONL 旁維護以雜湊命名的狀態收據，不重掃日益增長的追蹤檔；若寫入過程意外中斷，下次重試可安全恢復。
- **Fail-Open 隔離與嚴格隱私邊界**：Hook 絕不讀取 Codex 內部資料庫，亦不記錄完整 Prompt、對話內容、Tool Input、推理過程或 Token 用量；僅保留單行任務標題與唯讀 Git 中繼資料，異常時 fail-open 不阻塞開發。
- **明確預覽確認後再冪等匯入（Idempotent Merge/Upsert）**：無論是 Agent Trace JSONL 或唯讀本機 Git 歷史，皆須由使用者選檔、檢視預覽清單並明確確認後，才寫入本機 JSON 資料庫（`%LOCALAPPDATA%\AgentSessionTracker\sessions.json`），零外部資料庫伺服器依賴。

---

## 實際畫面（Real WPF UI）

### 1. 專案、任務與主／子 Agent 工作階段階層總覽

在已編譯的 WPF 主視窗中呈現專案、任務、狀態統計卡，以及主／子 Agent 的角色、結果狀態、`ParentRunId`、`ConversationId`、分支與 Commit 對應資訊。

![Project, task, and linked agent sessions in the compiled WPF application](docs/assets/workspace-sessions.png)

### 2. Agent Trace JSONL v1 匯入預覽與確認流程

選取追蹤檔後先於上方預覽區逐筆顯示解析出的事件動作與父子關聯，經使用者點擊 **Confirm import** 確認後才執行冪等 `Merge/Upsert`。

![Agent Trace import preview in the compiled WPF application](docs/assets/trace-import-preview.png)

---

## 架構與端對端追蹤管線

### 1. Trace 蒐集至本機呈現管線

```mermaid
flowchart LR
    A["Opt-in Codex Hooks<br/>Start · Stop · Interrupt · Subagent"] --> B["Local Agent Trace<br/>JSONL v1 (O(1) Receipts)"]
    B --> C["使用者選檔與預覽<br/>AgentTraceImportService"]
    C --> D["明確確認<br/>Idempotent Merge/Upsert"]
    D --> E["本機 JSON 持久化<br/>%LOCALAPPDATA%\\AgentSessionTracker"]
    E --> F["WPF 專案 / 任務 /<br/>主副 Agent 階層介面"]
```

### 2. Solution 分層架構

```mermaid
flowchart LR
    Core["AgentSessionTracker.Core<br/>領域模型 · Validator · JSON Repo · Git/Trace Import"]
    Wpf["AgentSessionTracker.Wpf<br/>MainWindowViewModel · Commands · File Dialogs"]
    Tests["AgentSessionTracker.Tests<br/>MSTest (109 tests: Core / WPF / Hook Emitter)"]

    Wpf --> Core
    Tests --> Core
    Tests --> Wpf
```

- **本機資料存放位置**：預設儲存於 `%LOCALAPPDATA%\AgentSessionTracker\sessions.json`（定義於 `AgentSessionTracker.Wpf/App.xaml.cs`），並支援完整 JSON 匯出備份與還原。
- **唯讀 Git 歷史匯入**：透過獨立 `ProcessGitCommandRunner` 唯讀讀取其他本機倉庫的提交紀錄並預覽匯入。
- **公開交換規格與 Hook 操作手冊**：詳見 [AGENT_TRACE_SCHEMA.md](AGENT_TRACE_SCHEMA.md) 與 [docs/CODEX_HOOKS.md](docs/CODEX_HOOKS.md)。

---

## 建置前提與驗證方式

### 環境需求

- Windows + **Visual Studio 2019**（含 `.NET Framework 4.8` 開發工具與 Visual Studio 內建 **MSTest / TestWindow** 元件；`AgentSessionTracker.Tests.csproj` 直接參考 Visual Studio 內建 MSTest v1 組件，無需外部 NuGet 套件）

### 啟動與驗證命令

1. **啟動桌面應用程式**：以 Visual Studio 2019 開啟 `AgentSessionTracker.sln`，將 `AgentSessionTracker.Wpf` 設為啟動專案，建置 `Debug | Any CPU` 後啟動。
2. **執行命令列建置與全套測試**（透過 `vswhere.exe` 自動定位 Visual Studio MSBuild 與 `vstest.console.exe`）：

```bat
verify.cmd
```

最新實跑驗證（2026-12-22，Debug | Any CPU）：**Rebuild 成功、0 warnings、0 errors、`109 / 109 Tests PASS`、`Verification passed.`（exit code 0）**。

---

## English Summary

**Agent Session Tracker** is a local .NET Framework 4.8 WPF / MVVM desktop tool for tracking AI-agent development workflows across projects, tasks, branches, and commits. It combines opt-in repository hooks (capturing start, stop, interrupt, and subagent events with O(1) crash-safe retry receipts and a strict fail-open privacy boundary), explicit preview-before-import Agent Trace JSONL v1 `Merge/Upsert`, read-only local Git history import, and full JSON backup/restore without requiring any external database server. Verified at **109 / 109 MSTest passing (0 warnings)**.

---

**Portfolio Navigation:** [← Bestluoder Profile](https://github.com/Bestluoder) · [← TradingPractice](https://github.com/Bestluoder/TradingPractice) · [← MarketReplayLab](https://github.com/Bestluoder/MarketReplayLab) · **AgentSessionTracker** · [License (MIT)](LICENSE)
