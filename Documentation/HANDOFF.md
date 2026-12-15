# EPIC 项目交接｜先跑通一件，再改代码

**2026-12-14 · Unity 6000.6.0f1 · [仓库主页](https://github.com/epic699/epic) · [下载两页 Word 版](./EPIC-Handoff.docx)**

玩家负责派工、装夹、送料、领取和交付，堆垛机负责存取，3 台机械臂给 7 台 CNC 上下料。默认人工派工、单道加工，支持多机并行。**先让底栏「交付」从 0/12 变成 1/12。**

## 第一次打开

安装 Git LFS 后，在准备存放工程的目录执行以下命令。已有仓库可直接在工程根目录执行最后一行。

```sh
git lfs install
git clone https://github.com/epic699/epic.git
cd epic
git lfs pull
```

用 Unity Hub 添加 **epic 根目录**（含 Assets、Packages、ProjectSettings）。导入后打开 [FactoryLayout.unity](../Assets/Scenes/FactoryLayout.unity)，点 Play，再点 Game 窗口。无需 Unity MCP。图标或音效缺失时先检查 LFS。

## 单工位夹具

Fixture.prefab 使用 Assets/Models/托盘夹具.fbx 的盘面和四个夹爪。每盘只装一件，瞄准中心放料。盘边四个抓取点供机械臂从不同方向接盘。旧模型层级保留为禁用状态以维持场景引用。入库和两个工作区的放置投影在运行时复用单槽外观。

## 第一件怎么做

| 步骤 | 操作与成功标志 |
| --- | --- |
| 1　开单派工 | 按 **Enter** 启动默认 12 件订单。按 **F** 进入全景，点「订单管理 / 派工」→ MO-001 → MO-001-01 → CNC 01。确认工件行出现 CNC 01，按 F 返回。F2 是自由演示，不计产量。 |
| 2　装夹 | 用 WASD 移动、鼠标瞄准。按 **1** 选空槽，按 **E** 拿空托盘，再对准人工装夹台按 E 放盘。拿一件原料，瞄准台上的空盘按 E 装夹。瞄准盘沿取整盘。 |
| 3　入库 | 手持整盘靠近入库口，看到绿色投影后按 **E**。等堆垛机把托盘放上货架。入库后原料锁定，不能单独取下。 |
| 4　出库 | 按 **F** →「仓储管理」→ 选有货库位 →「指定出库」。按 F 返回，到出库口选空槽，瞄准盘沿按 **E** 接盘。首件可以全程手拿。 |
| 5　加工 | 到 **1 号工作区** 的交接台，对准投影按 **E**。等机械臂上料、加工、退盘。机床变空闲后，等平台提示可取盘。 |
| 6　领取 | 在原交接台取回成品盘。按完整引导再入库、指定出库一次，把成品盘送回人工装夹台。放盘后选空槽，瞄准**成品本体**按 **E** 卸夹。取下成品后，空盘可继续装夹。 |
| 7　交付 | 手持成品，瞄准装夹台旁 FG 成品架的空位按 **E**。货位显示工件编号，底栏显示「交付 1/12」。按 **F** →「仓储管理」→「成品交付」查看详情。 |

**常用键**　1–4 切换槽位，0 空手推车，Q 放下或松车，滚轮调距离，P 暂停或继续，H 切换完整引导、直送引导和关闭，F3 切换画质。显存紧张时选「节能」。

## 卡住时先看这里

| 现象 | 先检查 |
| --- | --- |
| 不知道下一步 | 按 H 切回完整流程，或按 F 点顶部「待办」的「查看」。新单看过会消点，待派工、出库和异常等需处理后才消点。 |
| 推车或交接没反应 | 按 0 空手后对准推车按 E。确认车上有盘、工件已派工、工作区正确，等绿色投影再按 E。取物时切回 1–4 的空槽。 |
| 加工完没计数 | 「已加工」还要卸夹领取。瞄准盘沿会拿走整盘，瞄准装夹台上的成品才会领取。 |
| 机床故障 | 先等托盘退回，取回后在「订单管理 / 派工」选原工件，指定可用机床，按新工作区重新送料。巡检挂起时先看「产线监测」。 |

## 接手开发

- **布局**　1 号区为 CNC 01–03，由 1 号臂服务。2 号区为 CNC 04–07，由 2、3 号臂服务，按目标机床决定是否经辊道交接。库位从底层到顶层为 01–04、05–08、09–12。界面各层按号排列，实际取放以库位 ID 为准。
- **改编号**　编辑模式修改各 Machine identifier 的 Text Mesh 文本，保证 CNC 01–07 唯一，再执行「EPIC → 按 Machine identifier 同步机床编号」并保存场景。移动机床后还要复查地轨行程和交接动画。
- **代码入口**　下表文件位于 [Assets/Scripts/Factory](../Assets/Scripts/Factory)。多人协作时，同一时间由一人保存主场景。移动资源要保留对应的 `.meta`。

| 要改什么 | 先看哪些文件 |
| --- | --- |
| 订单、派工与账本 | FactoryProductionLine.cs、FactoryDispatch.cs、FactorySimulationKernel.cs |
| 拾取、装夹与引导 | FactoryCarryInteraction.cs、FactoryCarryGuide.cs、FactoryItemSocket.cs |
| 仓储、机械臂与交接 | FactoryWarehouseTransfer.cs、FactoryPalletTransfer.cs、FactoryPalletDelivery.cs |
| 电脑页面与红点 | DirectFactoryControls.cs、FactoryConsoleNotices.cs、FactoryOrderPanel.cs、FactoryWarehousePanel.cs |
| 巡检、通信与记录 | FactoryInspection.cs、FactoryDeviceLink.cs、FactoryRunLog.cs |

## 改完怎样验收

先保存场景并退出 Play。以下两项从 Unity 菜单分别运行，等前一项结束再启动下一项。退出 Play 会清空本轮临时进度。

| 菜单 | 查看工程根目录下的结果 |
| --- | --- |
| EPIC → 验证带报警完整12件订单 | `ValidationReports/pallet-order-fault.json` 应为 `passed=true`、`claimed=12`、`slotsVerified=12` |
| EPIC → 独立巡检 → 一键验收（进入 Play） | `ValidationReports/inspection.json` 应为 `passed=true` |

交接前已通过 12 件订单、12 库位、三机并行、故障改派及巡检测试。最后的库位排序改动已通过编译和索引核对。**手动复查**时，在首次入库前点仓储管理底层左一，确认右侧显示「库位 01」，点「设为下一盘入库位」，核对首盘上架位置。

排错时在控制台点「导出运行记录」。Windows 下到 `%USERPROFILE%\AppData\LocalLow\DefaultCompany\EPIC\FactoryRuns` 找本轮目录。先看 `snapshot.json` 的当前状态，再按工件编号查 `events.jsonl`。这些记录用于排查，不能恢复一轮 Play 进度。
