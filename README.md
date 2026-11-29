# CATIA Mouse Gestures（CATIA V5 鼠标笔势插件）

[![License: CC BY-NC-SA 4.0](https://img.shields.io/badge/License-CC%20BY--NC--SA%204.0-lightgrey.svg)](https://creativecommons.org/licenses/by-nc-sa/4.0/)
[![Platform: Windows](https://img.shields.io/badge/Platform-Windows%2010%2F11-blue.svg)](#)
[![Target: CATIA V5](https://img.shields.io/badge/Target-CATIA%20V5%20(x86%20%26%20x64)-orange.svg)](#)
[![Size](https://img.shields.io/badge/Binary-~85%20KB%20Zero--Dependency-brightgreen.svg)](#)

将 **SolidWorks 经典的 12 向可视化鼠标笔势轮盘** 原汁原味移植到 **CATIA V5** 的轻量级原生工具！  
仅 **~85 KB**、免安装、零外部依赖，支持**自动识别 CATIA 工作台**、**全可视化自定义笔势与本机命令库一键搜索**，且**完全不与 CATIA 中键+右键旋转/缩放冲突**。

<p align="center">
  <img src="docs/wheels_preview.png" alt="CATIA Mouse Gestures 4套12向轮盘实机渲染预览" width="660" />
</p>

---

## ✨ 核心特性

- **🎯 自动识别当前工作台（4 套独立 12 向轮盘）**  
  通过 CATIA V5 原生 COM 接口（`CATIA.Application` → `GetWorkbenchId()`）实时自动判断当前处于 **零件 (`PrtCfg`) / 草图 (`CS0WKS`) / 装配体 (`Assembly`) / 工程图 (`Drw`)**，进出草图 0.18 秒内自动切换对应轮盘，无需手动切换。
- **🖱️ SolidWorks 原生手感，零冲突避让 CATIA 三维操作**
  - 默认 **按住右键拖动** 呼出轮盘（与 SolidWorks 肌肉记忆完全一致）：
    - **中键 + 右键** 旋转/缩放 3D 视图 → **100% 放行不拦截**；
    - **右键短按**（未拖动）→ **正常弹出 CATIA 原生右键菜单**；
    - **右键拖动 ≥ 14px** → 弹出不抢焦点的半透明 12 向轮盘，**划出外圈自动甩手触发**（可开关），退回圆心松手或按 `Esc` 取消。
  - 同时支持在设置/托盘切换为 **鼠标侧键 1/2 拖动** 或 **Alt + 右键拖动**。
- **⚡ 专为高回报率鼠标优化（防 Windows 掉钩）**  
  底层 `WH_MOUSE_LL` 钩子运行在独立的 `AboveNormal` 纯消息循环线程中（零 GDI+ / 零 COM / 零进程枚举阻塞），配合静态底环缓存与 60FPS 合并渲染，即使使用 1000Hz–8000Hz 电竞鼠标也稳如泰山、极低 CPU 占用。
- **🛠️ 完整可视化自定义功能（开箱即改）**
  - **可视化 12 向编辑画布**：左键点击任意扇区即可编辑，右键直接在画布上试滑预览真实轮盘；
  - **内置 CATIA 本机命令库搜索器**：点击 **「🔍 从本机 CATIA 命令库搜索并一键填入」**，自动扫描你本机 CATIA 的中英文命令表与官方图标库，搜「倒圆角 / 孔 / 阵列 / 抽壳 / Fillet / Hole」双击即可一键填入命令与官方透明图标；
  - **支持 3 种槽位动作**：`CATIA 内部命令 (StartCommand)`、`模拟快捷键 (Hotkey)`、`空槽位 (禁用)`；
  - **一键测试执行 + JSON 导入/导出 + 开机自启动**，轻松备份或分享自己的专属配置。
- **📦 自动探测 CATIA 安装路径与官方图标**  
  启动时自动从运行中的 `CNEXT.exe` 进程或注册表查找 CATIA V5 安装目录（同时兼容 32 位 `intel_a` 与 64 位 `win_b64`），自动加载并去底透明化渲染 CATIA 官方 `I_*.bmp` 图标。

---

## 🚀 快速使用

### 1. 选择对应的程序版本
| 你的 CATIA V5 架构 | 安装目录特征 | 请运行 |
|---|---|---|
| **32 位 CATIA V5**（如 V5R21 32位） | 路径含 `intel_a` | `CatiaGestures.exe`（或直接双击 `启动CATIA鼠标笔势.bat`） |
| **64 位 CATIA V5**（常见于 V5R21–V5-6R20xx） | 路径含 `win_b64` | `CatiaGestures-x64.exe` |

> **提示**：请确保本工具与 CATIA V5 以**相同权限级别**运行（通常均为普通用户权限；若你的 CATIA 以管理员身份运行，请也右键以管理员身份运行本工具，否则 Windows 会拦截跨权限 COM 与鼠标钩子）。

### 2. 启动与基本操作
1. 双击 **`启动CATIA鼠标笔势.bat`** 启动并打开可视化设置窗口（平时仅需静默驻留后台可双击 **`后台静默启动.bat`**）。
2. 切入 CATIA V5 窗口，在空白处 **按住鼠标右键并朝目标方向拖动** 即可弹出对应工作台的 12 向轮盘：
   - 划过外圈自动触发（同 SolidWorks 甩手习惯），或在目标扇区松开右键触发；
   - 拖回中心圆内松手、或按 `Esc` 取消本次手势。
3. 右下角系统托盘图标：
   - **双击**：打开可视化设置与试滑预览窗口；
   - **右键**：快速启用/暂停、切换触发按键、强制锁定某一轮盘模式、重新挂载鼠标钩子、查看日志或退出。

---

## 🎨 如何自定义你的专属笔势

双击托盘图标打开设置界面：

1. **选择要修改的模式与方向**：点击左上角 `零件 / 草图 / 装配体 / 工程图` 标签页，然后在轮盘图上**左键点击任意一个扇区**。
2. **方式 A — 一键搜索本机 CATIA 命令（推荐）**：  
   点击右侧 **「🔍 从本机 CATIA 命令库搜索并一键填入...」**，输入中文或英文关键词（例如 `倒圆角`、`孔`、`抽壳`、`阵列`、`Fillet`），双击即可自动填好显示名、中英文 `StartCommand` 命令名和官方图标！
3. **方式 B — 手动配置 / 绑定快捷键 / 清空槽位**：
   - 将「动作类型」切换为 `模拟快捷键 (Hotkey)` 可绑定任意组合键（如 `Ctrl+Z`、`Ctrl+Y`、`Alt+F`、`F21`）；
   - 点击 **「清空此格」** 可禁用不想使用的方向；
   - 点击 **「在 CATIA 中测试执行」** 可立即验证该命令在当前 CATIA 工作台是否生效；
   - 点击 **「保存此格与全部设置」** 生效（所有配置保存在程序同目录的 `gestures_config.json` 中，也可通过「导出配置 / 导入配置」备份或分享）。
4. **画布试滑预览**：直接在左侧轮盘预览画布上**按住右键拖动**，即可实时体验修改后的真实悬浮轮盘手感！

> **英文版 CATIA 用户注意**：在设置窗口顶栏取消勾选 **「优先中文 CATIA 命令」** 即可自动使用英文 `StartCommand` 命令名。

---

## 🧭 默认 4 套 × 12 向笔势一览（12 点起顺时针）

| 方向 | 零件 (`Part`) | 草图 (`Sketch`) | 装配体 (`Assembly`) | 工程图 (`Drawing`) |
|---|---|---|---|---|
| **12 点** | 草图 (`草图`) | 直线 (`直线`) | 快速约束 (`快速约束`) | 尺寸 (`尺寸`) |
| **1 点** | 凸台 (`凸台`) | 矩形 (`矩形`) | 相合约束 (`相合`) | 圆 (`圆`) |
| **2 点** | 凹槽 (`凹槽`) | 圆角 (`圆角`) | 命名视图 (`已命名的视图`) | 链式尺寸 (`链式尺寸`) |
| **3 点** | 多截面实体 (`多截面实体`) | 延长孔 (`延长孔`) | 右视图 (`* 右`) | 零件序号 (`零件序号`) |
| **4 点** | 旋转体 (`旋转体`) | 旋转阵列 (`旋转`) | 全部适应 (`全部适应`) | 矩形 (`矩形`) |
| **5 点** | 旋转槽 (`旋转槽`) | 三点弧 (`三点弧`) | 缩放区域 (`缩放区域`) | 直线 (`直线`) |
| **6 点** | 镜像 (`镜像`) | 圆 (`圆`) | 仰视图 (`* 仰`) | 文本注释 (`文本`) |
| **7 点** | 基准轴/线 (`直线`) | 智能约束 (`约束`) | 背视图 (`* 背`) | 剖视图 (`偏移剖视图`) |
| **8 点** | 基准面 (`平面`) | 套索选择 (`手绘选择框`) | 平移 (`平移`) | 局部视图 (`详细信息`) |
| **9 点** | 多截面切除 (`已移除的多截面实体`) | 快速修剪 (`快速修剪`) | 左视图 (`* 左`) | 孔/直径标注 (`直径尺寸`) |
| **10 点** | 肋/扫描 (`肋`) | 投影 3D 元素 (`投影 3D 元素`) | 重做 (`Ctrl+Y`) | 物料清单 (`物料清单`) |
| **11 点** | 开槽/扫切 (`开槽`) | 镜像 (`镜像`) | 正视图 (`* 正`) | 正视图 (`正视图`) |

---

## 🔧 从源码自行编译

无需安装 Visual Studio 或任何第三方依赖，Windows 自带的 `.NET Framework 4.x` 即可 3 秒编译：

```powershell
# 编译 32 位版本 (CatiaGestures.exe，适用于 intel_a)
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Platform x86

# 编译 64 位版本 (CatiaGestures-x64.exe，适用于 win_b64)
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Platform x64

# 同时编译 32 位和 64 位双版本
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Platform both
```

### 目录结构
```text
catia-mouse-gestures/
├── src/
│   ├── Program.cs              # 程序入口、单实例保护、DPI 适配与系统托盘
│   ├── Config.cs               # 配置模型、JSON 持久化、CATIA 路径自动探测与开机自启
│   ├── CatiaBridge.cs          # CATIA COM 后台 STA 桥接、工作台自动识别与命令/快捷键执行
│   ├── MouseHook.cs            # 独立高优先级 Win32 WH_MOUSE_LL 钩子线程与手势状态机
│   ├── WheelOverlay.cs         # UpdateLayeredWindow 半透明 12 向轮盘与静态底环 60FPS 渲染
│   ├── IconCache.cs            # CATIA 官方 BMP 图标加载与边界 BFS 透明去底缓存
│   ├── CatiaCatalogBrowser.cs  # 本机 CATIA 命令库 (.CATNls/.CATRsc) 实时搜索选取器
│   └── SettingsForm.cs         # 可视化轮盘自定义编辑器与右键试滑画布
├── docs/
│   └── wheels_preview.png      # 4 套 12 向轮盘实机效果图
├── build.ps1                   # 一键零依赖编译脚本 (x86 / x64 / both)
├── 启动CATIA鼠标笔势.bat        # 启动并打开可视化设置界面
├── 后台静默启动.bat             # 后台静默驻留托盘启动
├── LICENSE                     # CC BY-NC-SA 4.0 开源协议
└── README.md
```

---

## ❓ 常见问题排查 (FAQ)

1. **提示「未连接到 CATIA COM」怎么办？**
   - 确认 CATIA V5 已经打开；
   - 确认 32 位 CATIA（`intel_a`）运行 `CatiaGestures.exe`，64 位 CATIA（`win_b64`）运行 `CatiaGestures-x64.exe`；
   - 确认没有一边是管理员权限运行、另一边是普通权限运行；
   - 若仍未注册 COM，可以管理员身份运行一次 `CNEXT.exe /regserver`。
2. **提示「未知命令：xxx」？**
   - CATIA 的 `StartCommand` 与当前激活的工作台以及界面语言相关（例如在草图模式执行 3D 凸台会报未知命令，或英文版 CATIA 需要取消勾选「优先中文 CATIA 命令」）；
   - 打开设置窗口 → 选中对应扇区 → 点 **「从本机 CATIA 命令库搜索」** 或看 **「运行日志」** 即可快速核对。
3. **轮盘里只看到文字缩写、没有 CATIA 官方图标？**
   - 点击设置窗口顶栏的 **「图标目录...」**，手动指向你电脑上 CATIA 的 `...\resources\graphic\icons\normal` 文件夹即可。

---

## 📜 开源协议

本项目采用 **[知识共享 署名-非商业性使用-相同方式共享 4.0 国际许可协议 (CC BY-NC-SA 4.0)](LICENSE)** 发布：

- ✅ **自由修改与分发**：欢迎其他开发者自由复制、研究、修改和二次开发；
- ✅ **衍生作品强制开源（ShareAlike）**：任何基于本项目修改或二次开发的产品，都**必须同样遵循 CC BY-NC-SA 4.0 协议开源发布**；
- 🚫 **禁止商业化用途（NonCommercial）**：严禁将本项目或其二次衍生产品用于任何商业目的（包括售卖、收费打包、商业软件集成等）。

---

## 🐾 作者

- **极其猫（gemini 4 Neon/Hydrogen）** 完成全部创作任务
- **ZhangHongyang（极其猫的好伙伴）** 完成调试任务，并且负责给猫猫提供情绪价值和猫粮
