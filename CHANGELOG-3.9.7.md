# AstronautMod 3.9.7 — SFS 1.6 / 1.7 修复版

## 修复内容

- **读档与乘员状态**：以目标存档的生死、座位及 EVA 数据为准，移除按零件名称回填乘员和按任务死亡名单强制复活的逻辑；按座位对象追踪占用，防止延迟销毁旧座位影响新座位。
- **保存**：移除创建/解雇时的重复写盘；世界保存只写自己的目标目录，不再用原生辅助方法反向污染当前世界缓存。名册采用临时文件替换，并按快照顺序拒绝较旧的后台写入。首次创建乘员时补齐新世界必要文件；写入失败保留原文件并记录错误。
- **回退与清场**：重建窗口在每次 LoadSave 结束或抛异常时关闭，不再依赖 SpawnBlueprint 或 30 秒超时；清场不会删除旗帜外观记录。
- **碰撞与回收**：在舱体/火箭碰撞销毁入口处理乘员死亡，避免等待 Unity 延迟销毁时丢失原因；恢复可回收载人舱的回收路径，其它调用仍能获取真实 HasCrew。
- **座位与控制权**：容量优先读取部件自身变量；缩减座位时保持变量编号对应关系。注入舱座位变化会同步该部件的 ControlModule，探测器等独立控制部件不受影响。
- **EVA 燃料**：自动补满仅在实际出舱时应用，加载存档不再重置为满燃料；出舱失败后清理临时燃料覆盖值。
- **兼容性与 UI**：UITools 改为可选反射依赖，未安装时核心功能仍可编译/加载；1.7 使用已有的原生高度/速度短标签，1.6 保留安全文本处理；兼容中文全角冒号。
- **双版本同一 DLL**：1.6 的 `StatsMenu.DrawText(int,string)` 在 1.7 变成三个参数（第三个为可选参数）。改为按实际签名调用，避免单独编译成功但跨版本运行时报 MissingMethodException。
- **图标与性能**：燃料管图标只调整零件栏取景框，不修改部件 Transform，不影响燃料箱及整箭预览；遥测更新移到逐帧入口，由用户设置的刷新率限频；任用菜单每次筛选只收集一次占用列表。
- **加载生命周期**：Load 不再销毁 Early_Load 刚创建的持久对象；切换世界清理任务缓存；可选 Custom Save Data 不复用上一个世界的快照。

## 构建与校验

默认从相邻 `PCSFS_Reverse/original_dlls` 构建，或指定游戏的 Managed 目录：

```powershell
dotnet build AstronautMod.csproj -c Release -p:DllDir="C:\Games\Spaceflight Simulator\Spaceflight Simulator_Data\Managed"
```

不再需要传入 UITools.dll。`tools/CompatibilityCheck` 校验编译后 DLL 的游戏成员引用、Harmony 目标及参数/注入字段、保存补丁的 IL 模式，并执行不依赖 Unity 原生引擎的数据回归测试。测试输出与两版构建结果放在发行目录的 `validation.txt`。

编译与静态/托管测试不能替代游戏内验证。重点试玩：创建/解雇后切场景、同型号多座舱分配、EVA 低燃料快存快读、碰撞死亡后读取生前/死后存档、回收载人舱、空舱+探测器控制、缩减座位、旗帜读档、1.6/1.7 设置页。

## 安装

1. 退出游戏。
2. 备份现有 `Mods/AstronautMod/AstronautMod.dll`。
3. 用发行目录中的 `AstronautMod.dll` 替换它。保留 Flags、Textures 和设置文件。
4. 只保留一份活动的宇航员模组 DLL；旧名 AstronautUnlocker.dll 应移出 Mods。

从 GitHub Release 下载 `AstronautMod.dll`，或解压完整安装包后将 `AstronautMod` 文件夹放入游戏的 `Mods` 目录。
