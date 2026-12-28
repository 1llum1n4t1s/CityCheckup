---
name: run-citycheckup
description: CityCheckup（Cities Skylines II の mod と .cok セーブ整理ツール）をビルド・起動・実行し、整理ツールの画面操作やスクリーンショット撮影、テストを行う。
---

起動して操作できるのは Rust の整理ツール（`cok-inspector`）。`driver.ps1` が架空の `.cok` を作って開き、UI Automation と PrintWindow で読む。
専用の Windows デスクトップで動くので使用中の画面には出ない。ゲーム内 mod はゲームが要るので、ここではビルドとテストまで。
前提は Windows、Rust、PowerShell 7.4 以上。mod には .NET SDK と Bun。

## 起動して操作（まずこれ）

```powershell
cargo build
pwsh -NoProfile -File .claude/skills/run-citycheckup/driver.ps1 launch
pwsh -NoProfile -File .claude/skills/run-citycheckup/driver.ps1 tree
pwsh -NoProfile -File .claude/skills/run-citycheckup/driver.ps1 shot
pwsh -NoProfile -File .claude/skills/run-citycheckup/driver.ps1 quit
```

`tree` に 車 3・歩行者 5・市民 7・世帯 2・駐車中 4 が出れば成功。画面は `%TEMP%\run-skills\CityCheckup\shot.png`。
同じ架空セーブは CLI でも読める。

```powershell
.\target\debug\clean-beartris.exe "$env:TEMP\run-skills\CityCheckup\sample.cok"
```

別名保存には、実セーブの読み込み記録とゲームの `PipelinePlugin.dll` が要るため、架空セーブでは確かめられない。

## mod

```powershell
Set-Location mod/ui; bun install --frozen-lockfile; bun run typecheck; bun run build; Set-Location ../..
dotnet build mod/src/CityCheckup/CityCheckup.csproj -c Release
dotnet test mod/tests/CityCheckup.Core.Tests
```

mod の本体ビルドはゲームの DLL を参照する。既定は Git 管理外の `target/size-investigation/ref` で、無ければ `-p:GameManaged=<フォルダー>` を付ける。
ゲーム内の確認手順は `docs/agents/verification.md`。

## テスト

```powershell
cargo test --lib clean::tests
```

`cargo test` の実セーブ用テストは、環境変数が無いと中身を確かめずに成功する。
