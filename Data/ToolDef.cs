using System;
using System.Collections.Generic;
using ClassSoftwareHub.Desktop.Pages.Tools;

namespace ClassSoftwareHub.Desktop.Data;



public enum ToolGroup
{
    Classroom,
    Utility,
    System,
}

public sealed class ToolDef
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";

    
    public ToolGroup Group { get; init; } = ToolGroup.Classroom;
    public string Desc { get; init; } = "";
    
    public string Glyph { get; init; } = "";
    
    public Type? Page { get; init; }

    /// <summary>
    /// 非空表示这个工具是独立窗口而不是页面（2026-12-05）。
    /// 窗口型工具不进导航与工具页（<c>NavLayout.Tools</c> 把它们滤掉），入口走侧边栏 / 托盘 / 右键；
    /// 搜索命中或深链进入时由 <c>ShellPage.NavigateTagCore</c> 打开窗口并恢复原选中项。
    /// 目前只有 Markdown 工具（工作台）走这条，页面版已停用。
    /// </summary>
    public Type? WindowType { get; init; }

    
    
    
    
    
    
    
    public string? WebToolId { get; init; }

    
    
    
    
    
    
    
    
    
    
    
    
    public bool Standalone { get; init; }

    /// <summary>暂时隐藏：仍留在工具表与路由里，但不进导航与搜索，深链仍可打开。</summary>
    public bool Hidden { get; init; }

    /// <summary>
    /// 所属的前瞻功能开关（<see cref="Services.FeatureGateKeys"/>，2026-12-26 加）。
    /// 非空时：该开关关闭，这个工具就像隐藏一样不进导航 / 搜索，深链也回首页。
    /// </summary>
    public string? GateKey { get; init; }

    public override string ToString() => Name;
}







public static class ToolCatalog
{
    public static readonly List<ToolDef> All = new()
    {
        new ToolDef
        {
            Id = "image-color", Name = "图片取色",
            Group = ToolGroup.Utility,
            Desc = "导入图片后自动提取一组柔和的配色（种子色 + 7 档明暗变体），单击色块即可复制。",
            Glyph = "\uE790", Page = typeof(ImageColorToolPage)
        },
        new ToolDef
        {
            Id = "pick-number", Name = "随机抽号",
            Desc = "按学号范围或班级名单随机抽取，可一次抽多个、抽过不重复，也能一键随机分组。",
            Glyph = "\uE716", Page = typeof(PickNumberToolPage)
        },
        new ToolDef
        {
            Id = "timer", Name = "课堂计时器",
            Desc = "倒计时 / 秒表，大字号便于投影，到达设定时间响铃。",
            Glyph = "\uE916", Page = typeof(TimerToolPage)
        },
        new ToolDef
        {
            Id = "clock", Name = "全屏时钟",
            Desc = "将屏幕变为大型时钟：可设置背景图与蒙版，全屏显示查看时间。",
            Glyph = "\uE740", Page = typeof(ClockToolPage)
        },
        new ToolDef
        {
            Id = "encoding", Name = "文件哈希校验",
            Group = ToolGroup.Utility,
            Desc = "拖入文件即得 MD5 / SHA-1 / SHA-256 / SHA-512，粘贴官方值自动核对。",
            Glyph = "\uE943", Page = typeof(EncodingToolPage)
        },
        new ToolDef
        {
            Id = "dotnet-env", Name = ".NET 环境",
            Group = ToolGroup.System,
            Desc = "按版本通道列出 .NET 运行时、ASP.NET Core、桌面运行时与 SDK 的安装情况，缺失或过旧的从微软官方源补装。",
            Glyph = "\uE756", Page = typeof(DotNetPage)
        },
        new ToolDef
        {
            Id = "qrcode", Name = "QR 局域网传输",
            Group = ToolGroup.Utility,
            Desc = "把链接或本机文件生成二维码，同一局域网内手机扫码即可打开或下载。",
            // 二维码字形走 IconGlyph.Qr：Win11 显示标准二维码图标（ED14），Win10 退到 E8B3。
            Glyph = Core.IconGlyph.Qr, Page = typeof(QrCodeToolPage)
        },
        new ToolDef
        {
            Id = "autoshutdown", Name = "自动关机",
            Group = ToolGroup.Utility,
            Desc = "按星期设定关机时间点，到达时间后自动关机；可直接关机（可设延迟），也可用系统原生的滑动关机。",
            Glyph = "\uE787", Page = typeof(ClassSoftwareHub.Desktop.Pages.AutoShutdownPage)
        },
        
        
        
        
        new ToolDef
        {
            Id = "function-plot", Name = "函数图像",
            
            
            
            Desc = "绘制函数与几何图形：支持显函数、隐函数、不等式、极坐标与参数方程，"
                   + "可作点、线段、圆、椭圆、双曲线与多边形，并能绘制平行线、垂线与切线。",
            Glyph = "\uE9D2", Page = typeof(ClassSoftwareHub.Desktop.Pages.FunctionPlotPage),
            
            WebToolId = "function-plot"
        },
        new ToolDef
        {
            Id = "disk-map", Name = "磁盘空间",
            Group = ToolGroup.System,
            Desc = "按占用面积画出目录结构，一眼看出空间被谁吃掉了；单击方块可逐层下钻。",
            
            Glyph = "\uE7F1", Page = typeof(DiskMapPage)
        },
        new ToolDef
        {
            Id = "equation", Name = "方程求解",
            Desc = "一次方程组给出精确分数解；一元方程按方程本身求根，支持平方、三角函数、对数与指数。",
            
            Glyph = "\uE8EF", Page = typeof(EquationPage),
            Hidden = true
        },
        new ToolDef
        {
            Id = "chemistry", Name = "化学方程式配平",
            Desc = "输入 A + B = C 形式的方程式即可算出最小正整数系数，并逐种元素核对左右原子数。支持括号与结晶水。",
            
            Glyph = "\uE80A", Page = typeof(ChemistryPage),
            Hidden = true
        },
        
        
        

        
        
        
        
        
        
        new ToolDef
        {
            Id = "easiguard", Name = "白板专杀",
            Group = ToolGroup.Utility,
            Desc = "到点结束希沃白板5 后台滞留的残留进程。只认白板家族（EasiNote*），不碰集控端与更新组件。",
            Glyph = "\uEA99", Page = typeof(ClassSoftwareHub.Desktop.Pages.EasiNoteGuardPage)
        },
        // 2026-12-13 转正：原「实验性功能」下唯一一项，验收通过后并入系统工具。
        // 图标取 E711（叉），与「系统功能」的 E7E8 区分开，导航内无第二处使用。
        new ToolDef
        {
            Id = "procguard", Name = "程序专杀",
            Group = ToolGroup.Utility,
            Desc = "为指定程序设定结束时间点，到点结束其后驻留的进程；每个程序独立配置时间点与开关，"
                   + "存在可见窗口时可选择跳过。",
            Glyph = "\uE711", Page = typeof(ClassSoftwareHub.Desktop.Pages.ProcessGuardPage)
        },
        new ToolDef
        {
            Id = "appdata", Name = "AppData 管理",
            Group = ToolGroup.System,
            Desc = "列出 AppData 下可安全清理的缓存目录，按占用排序，逐个确认后删除；禁碰区一律不列。",
            Glyph = "\uE8B7", Page = typeof(ClassSoftwareHub.Desktop.Pages.AppDataPage)
        },
        new ToolDef
        {
            Id = "repair", Name = "系统修复",
            Group = ToolGroup.System,
            Desc = "系统文件、组件存储、网络栈、系统服务的修复命令，按预设卡片执行，执行前原样列出命令。",
            Glyph = "\uE7EF", Page = typeof(ClassSoftwareHub.Desktop.Pages.SystemRepairPage)
        },
        
        

        
        
        
        
        
        new ToolDef
        {
            
            
            
            
            Id = "ppttouch", Name = "PowerPoint 触控优化",
            Group = ToolGroup.Utility,
            Desc = "放映时轻点屏幕翻到下一页，上下滑动切换页面，长按弹出放映菜单。",
            Glyph = "\uE786", Page = typeof(ClassSoftwareHub.Desktop.Pages.PptTouchPage)
        },
        new ToolDef
        {
            
            
            
            Id = "pagefile", Name = "虚拟内存",
            Group = ToolGroup.System,
            Desc = "逐个驱动器设置分页文件大小，重启后生效。",
            Glyph = "\uEDA2", Page = typeof(ClassSoftwareHub.Desktop.Pages.PageFilePage)
        },
        new ToolDef
        {
            
            Id = "ghostfile", Name = "幽灵文件清理",
            Group = ToolGroup.Utility,
            Desc = "清理删不掉、双击提示找不到路径的残留条目。",
            Glyph = "\uE7C4", Page = typeof(ClassSoftwareHub.Desktop.Pages.GhostFilePage)
        },
        new ToolDef
        {
            
            Id = "sysfeatures", Name = "系统功能",
            Group = ToolGroup.System,
            Desc = "休眠、快速启动、电源计划等系统开关，排队后一次授权写入。",
            Glyph = "\uE7E8", Page = typeof(ClassSoftwareHub.Desktop.Pages.SystemFeaturesPage)
        },
        new ToolDef
        {
            
            Id = "systemtweaks", Name = "系统优化",
            Group = ToolGroup.System,
            Desc = "任务栏、资源管理器这些整机设置，选中后一次授权统一应用。",
            Glyph = "\uE713", Page = typeof(ClassSoftwareHub.Desktop.Pages.SystemTweaksPage)
        },
        new ToolDef
        {
            Id = "markdown", Name = "Markdown 工具",
            Group = ToolGroup.Utility,
            Desc = "独立窗口写作，所见即所得编辑，可切换 Markdown 源码；支持表格、公式、图片与导出。",
            Glyph = "\uE70F",
            WindowType = typeof(ClassSoftwareHub.Desktop.Views.Markdown.MicaEditorWindow)
        },
        // 2026-12-25：U 盘工具（仅设置；插入时的浮窗展示设备信息、最近文档与安全弹出）。
        new ToolDef
        {
            Id = "usb-tool", Name = "U 盘工具",
            Group = ToolGroup.System,
            Desc = "设置插入 U 盘时显示的贴边气泡浮窗，以及是否列出最近修改的文档。",
            Glyph = "\uE88E", Page = typeof(ClassSoftwareHub.Desktop.Pages.UsbToolPage)
        },
        // 2026-12-26：GitHub 本地加速（v1.3 清单 06–11；前瞻功能「本地反代」开启时才出现）。
        new ToolDef
        {
            Id = "localproxy", Name = "GitHub 本地加速",
            Group = ToolGroup.System,
            Desc = "通过本机中转加速 GitHub 下载，可选软件加速或全局加速。",
            Glyph = "\uE774", Page = typeof(ClassSoftwareHub.Desktop.Pages.LocalProxyPage),
            GateKey = Services.FeatureGateKeys.LocalProxy
        },
        // 2026-11-21 Nick 要求取消：单词默写整块移除（页面文件同时删除）。
    };

    /// <summary>
    /// 工具当前是否可用：没被 Hidden 且所属前瞻功能开关（如有）已开启。
    /// 导航、搜索、首页推荐与实际路由共用这一处判断（2026-12-26）。
    /// </summary>
    public static bool IsAvailable(ToolDef tool)
    {
        if (tool.Hidden) return false;
        if (!string.IsNullOrEmpty(tool.GateKey) && !Services.FeatureGate.IsEnabled(tool.GateKey)) return false;
        return true;
    }
}
