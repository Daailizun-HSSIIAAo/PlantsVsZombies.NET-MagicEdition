# 编译引用目录

本目录用于放置宿主程序集 `LAWN.dll`，**不随仓库提交**（见根 `.gitignore`）。

运行安装脚本时会自动从 `-GameRoot` 指定的宿主执行目录复制：

```powershell
.\install.ps1 -GameRoot 'D:\PlantsVsZombies.NET'
```

也可以手工复制：

```powershell
Copy-Item 'D:\PlantsVsZombies.NET\DotNETPvZ_DX_PC\bin\Release\netcoreapp3.1\LAWN.dll' 'refs\LAWN.dll'
```

`LAWN.dll` 来自 PlantsVsZombies.NET 宿主工程（MIT，Copyright 2021 MnJS），运行时由宿主 `LAWN.exe` 提供，本 MOD 不会把它打包到输出目录。
