# 桌面搭子 · Desktop Buddy

鼠标移到 **Windows 原生桌面图标** 上，图标就会变成一个会表演的小角色，并用中文语音说一句解压的话。不同图标有不同形象、动作、表情、语气和轮换台词。原图标与快捷方式不被修改，双击行为照常使用。

## v0.2.0 有什么新变化

- 角色扩大到约 104 像素，在图标周围大幅跳跃、乱晃、绕圈、翻转或摇摆；挥手、弹性变形和彩点会跟着动作一起动。
- 开心会笑、委屈会流泪，另有狡黠、夸张和慵懒表情。语音使用不同的开场声、语速、音调和停顿，模仿笑、哭和吐槽。
- 常用桌面图标各有 3 句轮换台词；多次悬停会听到不同内容。托盘新增 3 种语气试听。
- 仍完全离线，使用 Windows 自带中文语音。实际情绪表现取决于本机安装的语音引擎。

## 直接使用

1. 从 [Releases](https://github.com/gwozrv6n87cb-rgb/desktop-buddy/releases) 下载 Windows x64 发布包并解压。每次提交的构建包也可在 Actions 页面下载。
2. 双击 `桌面搭子.exe`。应用只在系统托盘运行，不会打开单独的主界面。
3. 回到 Windows 桌面，把鼠标移到 **原来的** 微信、浏览器、回收站等图标上，停留约半秒。角色会从图标中蹦出来，边表演边开口说话。

托盘图标右键可以静音、试听 3 种语气、刷新图标位置或退出。再次打开程序时会提示它已经在运行。

声音使用 Windows 本地语音，优先选择已安装的中文语音；当前测试电脑已安装 Microsoft Huihui。应用不会上传桌面图标或语音文本。

## 从源码构建

需要 Windows 10/11、.NET Framework 4.8 和系统自带的 C# 编译器。打开 PowerShell，在项目目录运行：

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\build-native.ps1
```

输出位于 `dist/Desktop Buddy Native/桌面搭子.exe`。脚本也会生成可分发的 `dist/Desktop-Buddy-Windows-x64.zip`。应用无需安装 Node.js、Electron 或 npm。

需要检查 Explorer 图标枚举时，可以将 `native/DesktopIcons.cs` 与 `native/Probe.cs` 编译为控制台程序。角色和台词位于 `native/DesktopBuddy.cs`。

## 工作原理

应用读取 Explorer 桌面图标控件中的名称和位置。透明、可穿透鼠标的绘图层仅在指针悬停原生图标时绘制角色与气泡；指针离开后，原图标立即露出。语音使用 Windows Speech API 在本机播放。

## 隐私与兼容性

- 只读取桌面图标的名称和位置，不读取文件内容，不访问网络。
- 当前仅支持 Windows x64 的 Explorer 桌面图标。Explorer 重启后，应用会自动重新查找图标。
- Windows 系统需要有可用的语音和播放设备。托盘中的语气试听可立即检查播放。

## 许可证

[MIT](./LICENSE)
