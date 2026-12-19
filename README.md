# LBC Timer

**English** · [简体中文](README.zh-CN.md)

**Windows · Local TSV logs · Chinese interface**

If a render runs while you edit a report, both activities matter. LBC Timer keeps foreground focus, visible windows and inferred background computation on separate tracks. Overlapping tracks should never be added up as hours worked.

## Record a short session

Start with the Windows .NET Framework C# compiler and Windows Script Host available. Close any existing LBC Timer recorder before building.

```powershell
git clone https://github.com/junanxx9527-rgb/LBC-Timer.git
cd LBC-Timer
.\build.ps1
.\启动记录.vbs
```

Switch between two applications and open `查看今日记录.vbs`. Compare the foreground timeline with the background track. Click a block to inspect its source and correct its label. To stop recording, right-click the tray icon and select **退出**. Closing the dashboard leaves recording active.

## What stays on disk?

- `data/YYYY-MM-DD.tsv` holds foreground activity. Window or browser titles can reveal private information.
- `data/background-YYYY-MM-DD.tsv` stores visibility and computation evidence. It cannot establish that you were paying attention.
- `data/label-overrides.tsv` stores manual corrections. The focus timer uses session history to adapt intervals.

The optional **改进** panel sends period summaries and your prompt to a configured model endpoint when you request advice. Keep logs private. Automatic startup is optional and separate from recording.

[Build script](build.ps1) · [Source](src) · [Documentation](docs)

---

No standard license is declared here. Please contact the maintainer before redistribution or commercial use.
