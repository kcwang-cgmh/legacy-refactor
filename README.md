# Legacy Code Refactoring Framework

協助把 WinForms 舊專案（.NET Framework，C# 或 VB.NET）改成 WebAPI 加獨立前端。做法是**先整理規格，再寫新程式**：

```
① 掃描 ──→ ② AI 寫規格 ──→ 檢查遺漏 ──→ 同仁確認 ──→ ③ 寫新程式 ──→ ④ 新舊比對
   工具         skill          工具          人           尚未完成       尚未完成
```

## 前置準備

| 工具 | 安裝方式 |
| --- | --- |
| .NET 10 SDK | `winget install Microsoft.DotNet.SDK.10` 或[下載](https://dotnet.microsoft.com/download/dotnet/10.0) |
| Git | `winget install Git.Git` 或[下載](https://git-scm.com/downloads) |
| 支援 skills 的 AI 助手 | 例如 GitHub Copilot 或 Claude Code |

## 快速開始

1. 在 AI 助手開啟這個 repo。
2. 說「幫我把 D:\舊專案 整理成規格」，會使用 `write-spec` skill。
3. 規格會放在舊專案旁邊的 `<專案>-specs`，從 `總覽.md` 開始看，請熟悉業務的同仁確認。
4. 把同仁的回覆貼給 AI，請它更新規格。

⚠️ 舊專案、掃描結果和規格都含有 SQL 和資料表名稱，**不要放進公開的 repo**。交給 AI 之前，先拿掉密碼和真實資料。

只想掃描、不寫規格的話，看 [scanner/README.md](scanner/README.md)。

## 專案結構

```
legacy-refactor/
├── scanner/              ← 掃描舊專案、檢查規格有沒有遺漏的工具
├── .claude/skills/
│   ├── write-spec/       ← 從舊程式整理功能規格
│   └── commit/           ← 產生 commit 訊息
├── .github/              ← Copilot 的全域指示與程式慣例
└── vscode-extension/     ← 舊雛形的 VS Code 側邊欄，還沒改成新流程
```

## VS Code 擴充套件（舊流程）

`vscode-extension/` 的側邊欄仍是以前「分析 → 規劃 → 遷移」的做法，不會用到上面的掃描工具和規格。需要時可以自行打包（要先安裝 Node.js）：

```bash
cd vscode-extension
npm install
npm run compile
npx @vscode/vsce package --allow-missing-repository
```

```bash
code --install-extension legacy-refactor-helper-*.vsix
```
