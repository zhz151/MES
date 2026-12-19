# MES 前端页面结构参考
> 版本：V418（2026-12-19）
> 说明：本文档仅维护**现态**（上下文/页面清单/路由/菜单/权限/规范/链接台账）；历史版本变更记录已删除，需要时查 git 历史（`git log -- docs/frontend_pages.md`）。

> 本文档仅描述当前实现状态；历史变更见 git 提交记录。

---

## 1. 上下文定义

本项目中"上下文"按导航菜单分组定义，共 **14 个业务上下文**（按 `AppMenu.Root` 导航顺序）+ 首页 / 扫码操作 / 数据工具 / 用户管理：

| 上下文 | 导航标签 | RBAC 角色 | 页面数 | 列表页数 |
|-------|---------|----------|-------|---------|
| 首页 | 首页 | 所有 | 1 | 0 |
| 报表系统 | 报表总览 | ReportViewer/Editor/Full + Admin | 1 | 0 |
| 订单 | 订单管理 | OrderViewer/Editor/Full + Admin | 9 | 3 |
| 工单 | 工单管理 | WorkOrderViewer/Editor/Full + Admin | 15 | 5 |
| 物料 | 物料管理 | MaterialViewer/Editor/Full + Admin | 11 | 5 |
| 仓库 | 仓库管理 | WarehouseViewer/Editor/Full + Admin | 6 | 3 |
| 受托加工库 | 受托加工库 | EntrustedWarehouseViewer/Editor/Full + Admin | 10 | 6 |
| 计划排程 | 计划排程 | SchedulingViewer/Editor/Full + Admin | 3 | 3 |
| 生产执行 | 生产执行 | BatchViewer/Editor/Full + Admin | 16 | 6 |
| 质量 | 质量管理 | QualityViewer/Editor/Full + Admin | 35 | 17 |
| 设备 | 设备管理 | EquipmentViewer/Editor/Full + Admin | 8 | 4 |
| 产品标准 | 产品标准 | StandardViewer/Editor/Full + Admin | 18 | 9 |
| 基础资料 | 基础资料 | BasicDataViewer/Editor/Full + Admin | 3 | 3 |
| 生产参数 | 生产参数 | ProductionParamViewer/Editor/Full + Admin | 7 | 5 |
| 系统参数 | 系统参数 | ConfigurationViewer/Editor/Full + Admin | 6 | 6 |
| 扫码操作 | 扫码操作 | 所有（仅登录） | 2 | 0 |
| 数据工具 | 数据工具 | DataToolViewer/Editor/Full + Admin | 1 | 0 |
| 用户管理 | 用户管理 | UserViewer/Editor/Full + Admin | 1 | 0 |

> **计数口径**：「页面数」= 归属本上下文、**含 `@page` 路由**的 `.razor` 文件数（**无路由的弹窗不计入**，弹窗在各 §2 页块内以「（无路由）」单独标注；`Login.razor` 为全站登录页、不属任何上下文，未列表内）。「列表页数」= §3 清单中归属该上下文的行数，两列合计 153 页 / **75 个列表页**，与 §3「共 75 个列表页」一致。
> 设备上下文 8 = 台账/新增 2 + 维修记录/新增 2 + 保养记录/新增 2 + 点检记录/新增 2；`RepairExecute`（`/repair-execute`，设备扫码报维修）归 §2.13「其他页」。
> 仓库 6 = `WarehouseInventory` / `WarehouseInbound` / `WarehouseOutbound` / `InboundHistory` / `OutboundHistory`（`Pages/Warehouse/`）+ `MonthlyStock`（文件在 `Pages/Reports/`，菜单归「仓库管理 → 物料进出存报表」）。受托加工库已升为独立上下文（见 §2.8）。
> 受托加工库 10 = `EntrustedInventoryRaw` / `EntrustedInventoryFinished` / `EntrustedRawInbound` / `EntrustedFinishedInbound` / `EntrustedRawOutbound` / `EntrustedFinishedOutbound` / `EntrustedRawInboundHistory` / `EntrustedFinishedInboundHistory` / `EntrustedRawOutboundHistory` / `EntrustedFinishedOutboundHistory`（`Pages/Warehouse/`，后四页为包装页，主体复用无路由共享组件）。
> 扫码操作 2 = `ScanExecute`（`/mobile-report`，`Pages/Tools/`）+ `RepairExecute`（`/repair-execute`，`Pages/Equipment/`）。
> 质量 35 含成品包装（列表页 + 创建页）与无损检验报告（列表页 + 创建页）两个模块（§2.5）。
> 订单 9 = Orders / OrderProgress / OrderCreate / OrderDetail / ProductRequirement（5）+ Customers / CustomerCreate（2）+ EntrustedProcessings / EntrustedProcessingCreate（2）。

---

## 2. 各上下文详细页面清单

### 2.1 订单上下文

```
路由前缀: /orders, /customers, /orders/progress,
         /orders/entrusted-processing
菜单: 订单管理 → [订单列表, 受托加工登记, 客户管理]
      
      

┌─ 订单管理 ───────────────────────────────────────────────┐
│                                                           │
│  Orders.razor          /orders              [列表页+内联编辑]│
│  OrderProgress.razor   /orders/progress     [进度树子页,行内进入]│
│      └ 共享组件 Shared/OrderProgressTree.razor（首页「订单进度查询」卡复用同组件）│
│        阶段分支 → 重量叶之下再下沉「生产批次名单」：                    │
│        生产执行叶 = 在产 / 在途 两段，成品检验叶 = 单段；默认折叠，       │
│        展开后批号为蓝色可点 → 弹「批次执行进度」对话框                  │
│  OrderCreate.razor     /orders/create       [创建页]       │
│  OrderDetail.razor     /orders/{Id:int}     [详情页]       │
│  ProductRequirement.razor /orders/{orderId:int}/requirements [子页] │
│                                                           │
│  Customers.razor       /customers           [列表页]       │
│      ① 基本信息：客户编码/业务员/客户单位/最终用户/客户简称/状态/    │
│      联系人/联系电话/联系地址/备注（含客户简称，列偏好 v3）          │
│  CustomerCreate.razor  /customers/create    [创建页]       │
│      ⚠ 客户简称必填（表头红星 + 汇总校验），位于「最终用户」之后    │
│                                                           │
│  EntrustedProcessings.razor /orders/entrusted-processing [列表页]│
│  EntrustedProcessingCreate.razor                        │
│      /orders/entrusted-processing/create        [创建页] │
│      /orders/entrusted-processing/edit/{orderNo} [编辑页]│
│      ※ 受托加工登记（客户委托我方加工）：JG 单号 + 项次    │
│        （对外加工单号 = {OrderNo}-{Sequence:D2}）；登记来料 │
│        （形态/牌号/规格/支数/重量）、交付要求（形态/规格/   │
│        制造状态/要求交付率/要求交付日期）与计价（计价单位/  │
│        单价）；不走工单、直接生产；下游由「受托加工库」    │
│        来料区承接来料进库、成品区承接成品入库与交付        │
│                                                           │
│  列表页: Orders, Customers,                                 │
│          EntrustedProcessings           │
│                                                           │
└───────────────────────────────────────────────────────────┘
```

### 2.2 工单上下文

```
路由前缀: /workorders, /material-plan-overview,
         /workorders-demand-adjustment, /workorder-execution, /fixed-length-work-order-view
菜单: 工单管理 → 工单生成 /workorders、工单用料 /material-plan-overview、
          工单需求调整 /workorders-demand-adjustment、
          工单执行现况 /workorder-execution、定尺单定尺现况 /fixed-length-work-order-view
           （共 5 项）

┌─ 工单管理 ───────────────────────────────────────────────┐
│                                                           │
│  WorkOrders.razor          /workorders         [列表页+内联编辑]│
│  WorkOrderGenerate.razor   /workorders/generate [功能页]   │
│  WorkOrderRelation.razor   /workorders/relation [功能页]   │
│  WorkOrderDetail.razor     /workorders/{Id:int} [详情页]   │
│                                                           │
│  子页（嵌入在WorkOrderDetail中导航）:                        │
│  WorkOrderMaterialPlan.razor     /workorders/{id}/material-plan │
│  WorkOrderMaterialPlanCreate.razor /workorders/{id}/material-plan/create │
│  WorkOrderPiercingPlanCreate.razor /workorders/{id}/piercing-plan/create │
│  WorkOrderPiercingPlanEdit.razor   /workorders/{id}/piercing-plan/edit/{Id:int} │
│  WorkOrderInventoryPlanCreate.razor /workorders/{id}/inventory-plan/create │
│  WorkOrderFinishPlanCreate.razor   /workorders/{id}/finish-plan/create │
│  WorkOrderReworkPlanCreate.razor   /workorders/{id}/rework-plan/create │
│                                                           │
│  MaterialPlanOverview.razor /material-plan-overview [列表页]│
│  │
│                                                           │
│  WorkOrderExecution.razor         /workorder-execution            [列表页]  │
│                                                           │
│  OrderDemandAdjustment.razor      /workorders-demand-adjustment        [列表页]  │
│                                                           │
│  FixedLengthWorkOrderView.razor   /fixed-length-work-order-view  [列表页]  │
│                                                           │
│  列表页: WorkOrders, MaterialPlanOverview,                               │
│          WorkOrderExecution, OrderDemandAdjustment, FixedLengthWorkOrderView  │
│  ※ 页面文件在 Pages/WorkOrders/ 目录                        │
└───────────────────────────────────────────────────────────┘
```

### 2.3 计划排程上下文

```
路由前缀: /scheduling-plans, /cold-roll-plans, /batch-plans
菜单: 计划排程 → [工单排程, 冷轧排程, 生产执行计划]（共 3 项并列二级）

┌─ 计划排程 ─────────────────────────────────────────────┐
│                                                           │
│  WorkOrderSchedules.razor           /scheduling-plans                [列表页]     │
│  ColdRollPlans.razor                /cold-roll-plans                [列表页]     │
│  BatchPlans.razor                   /batch-plans                    [列表页·生产执行计划] │
│                                                           │
│  列表页: WorkOrderSchedules, ColdRollPlans, BatchPlans    │
│  ※ 生产执行计划工段 Tab 多选并集 + 无数据 Tab 自动隐藏    │
│     （计数端点 section-tab-counts）                       │
│  ※ 生产执行计划含「近日检验数据」独立卡片（独立按钮切换，  │
│     与「近日生产数据」并排于其右侧）；「近日生产数据」    │
│     行可按「工段+生产模式」点击筛选（仅显匹配行、合计行   │
│     按可见行重算、筛选 Chips 可清除，与生产记录页同款）   │
│  ※ 生产执行计划「生产批号」可点开弹窗：                    │
│     Shared/BatchProgressDialog（批次执行进度卡片，        │
│     不跳转详情页；需 BatchView 角色，无权限显纯文本）     │
└───────────────────────────────────────────────────────────┘
```

### 2.4 批次上下文

```
路由前缀: /batches, /production-records, /cut-length-data,
         /batch-weighings, /section-outsources, /outsource-vendors, /outsource-recoveries,
         /process-card-print
菜单: 生产执行 → [生产批次, 生产记录, 轧拉坯称重, 工段委外, 委外单位管理]
      （「定尺数据」不设菜单项，入口为「生产记录」页头按钮；
        「工艺卡打印」不设菜单项〔2026-12-13 删菜单项〕，入口为「生产批次」页头按钮）

┌─ 生产执行 ───────────────────────────────────────────────┐
│                                                           │
│  Batches.razor              /batches           [列表页]     │
│  BatchCreate.razor          /batches/create    [创建页]     │
│  BatchDetail.razor          /batches/{Id:int}  [详情页]     │
│  BatchEdit.razor            /batches/{Id:int}/edit [编辑页] │
│  ※ 创建页 / 编辑页「生产模式」区块四项规则：      │
│    ① 断切工段值 > 0 → 「断切处理」必填（提交 Snackbar 汇总）；    │
│    ② 冷轧 > 0 → 「内模规」自动填（外径 − 2 × 壁厚，1 位小数）；   │
│    ③ 固溶 或 光亮退火 > 0 → 「热处理温度」（牌号对照按工厂牌号    │
│    取建议固溶温度 + ±10℃）与「热处理保温」（壁厚 × 2.5 取整）    │
│    自动填；制造规格 / 工段值 `Immediate="true"` 逐字符触发，     │
│    条件消失即清空、可手工改写；④ 取消「跨生产模式不重复 + 全局   │
│    从 1 连续」→ 序号纯组内顺序（各组可各自从 1 开始）。         │
│    详见《批次模块详细设计》§4.11 / §4.11.1                     │
│  ※ 批次拆分走编辑页顶部「批次拆分 / 退出拆分」按钮 → 拆分模式    │
│    （批号可编辑 = 原批号 + 单个大写字母 A-Z，自动建议下一个未用  │
│    字母；来源固定单行「来自原批次」编号拆分，默认带出原批次领料  │
│    支数/重量；保存只创建子批次、原批次不动；保存后留在本页继续拆）│
│    批次列表页顶部有两条红色不可消除拆分通知（初始化 + 2 分钟轮询）│
│                                                           │
│  ProductionRecords.razor    /production-records [列表页]     │
│  ProductionRecordCreate.razor /production-records/create [创建页]│
│  ※ 新建页逐行照片入口（PhotoStageDialog + ScanPhotoPicker，│
│     拍照/相册双入口、自动压缩，提交后按返回 Id 逐张上传）；     │
│     列表编辑态可加/删、非编辑态只读查看；单条上限 4 张            │
│  ※ 支数/重量按「支数锚点」模型回填（投料/称重/断切/定尺 │
│     取距目标最近者）；断切/定尺本行取前序锚点×断切倍率；断切/   │
│     定尺「加工支数」必填（预填建议值，提交为空拦截）；手改支数  │
│     后重量按锚点单支重等比跟随、手改重量则锁定；软提示见        │
│     《批次模块详细设计》§4.21.1                                 │
│  ※ 支数锚点含第 5 类「过程检流转支数」（只认过程检； │
│     重量按 检验重量÷检验支数×流转支数 折算，成检排除）          │
│  CutLineData.razor          /cut-length-data   [只读列表页]   │
│  ※ 跨生产批号平铺查看全部定尺子表（入口＝生产记录  │
│    页头「定尺数据」按钮）；可排序 / 列筛选 / 执行日期与成品切割 │
│    长度区间筛选；无编辑/删除/打印/导出。列偏好键 `cut-line-data`│
│    (v1)、页面状态键 `cutlinedata`；三列组：生产信息 / 执行信息 /│
│    定尺明细（G3 `col-g3`）。详见《批次模块详细设计》            │
│                                                           │
│  BatchWeighings.razor       /batch-weighings   [列表页]      │
│  BatchWeighingCreate.razor  /batch-weighings/create [创建页] │
│  ※ 新建页逐行照片入口（拍照/相册双入口、自动压缩）；      │
│     列表编辑态可加/删、非编辑态只读查看（既有「附加照片」列）    │
│  ※ 16 列扁平顺序（称重日期 / 称重人 / 生产批号 / │
│    挂牌号 / 工单号 / 订单号 / 生产模式 / 工厂牌号 / 规格 /    │
│    支数 / 重量 / 理论单重 / 备注 / 附加照片 / 下生产模式 /    │
│    下模式规格）；「生产模式」＝所选「当前状态」；            │
│    新建页为列表式批量录入（A 记录填写 / B 填充数据   │
│    两组，B 组只读），数据源 GET batch-info，提交 POST       │
│    api/batch-weighing/batch；照片上限 4 张。详见《批次模块   │
│    详细设计》§3.15 / §3.16 / §4.21                         │
│                                                           │
│  SectionOutsources.razor    /section-outsources [列表页]     │
│  SectionOutsourceCreate.razor /section-outsources/create [创建页]│
│  OutsourceRecoveryCreate.razor /section-outsources/create-recovery [创建页]│
│                                                           │
│  OutsourceVendors.razor     /outsource-vendors [列表页]       │
│  OutsourceVendorCreate.razor /outsource-vendors/create [创建页]│
│                                                           │
│  OutsourceRecoveries.razor  /outsource-recoveries [列表页]   │
│                                                           │
│  （入缸登记走 /production-records/create，完工在列表页「完工登记」）   │
│                                                           │
│  ProcessCardPrint.razor     /process-card-print [功能页]     │
│                                                           │
│  列表页: Batches, ProductionRecords, │
│          BatchWeighings, SectionOutsources, OutsourceVendors,   │
│          OutsourceRecoveries                                   │
│  ※ Batches.razor 实现通知轮询（StartNotificationPollingAsync），│
│    每30秒检查工单变更通知；本页 4 个错疑派生列（执行匹配/流转判定/│
│    需调整/定尺存疑）默认隐藏，列选择器开启后仍可列头手动筛选     │
│  ※ ProductionRecords.razor 生产记录列表 3 组默认显隐：│
│    G1 执行信息（GroupKey=1）默认显 执行日期/生产批号/挂牌号/工单号/生产模式/│
│    工段名称/工厂牌号/制造规格/照片（订单号/执行序号/数据来源/更新时间 默认隐藏）；│
│    G2 产出数据 默认显 设备名称/班次/操作人/加工支数/加工重量/产类/备注/定尺子表/│
│    余料未切量；G3 酸洗去油完工信息（GroupKey=5）默认显 出缸状态/完工日期/完工操作人│
│    （完工班次/完工备注/完工来源 默认隐藏）； │
│    列偏好键 ColumnPrefsVersion="v8"（col_prefs_production-records_v8）； │
│    表格不使用 table-min-width+--table-min-width 强制最小宽，       │
│    对齐生产批次表格由内容撑开                                     │
│  ※ SectionOutsources.razor 工段委外： │
│    委外信息 隐 要求收回日期/紧急；回收信息 隐 非正常回收(支)/非正常回收  │
│    (重)/回收备注；计价三列（计价单位/单价/总价，委外信息组发出重量 │
│    后，默认隐藏，列显隐勾选可显），委外单位列档案下拉驱动（行内编辑 RenderEditVendorField │
│    取 active 档案按行工段过滤）、IsInternal 列只读派生显示；列偏好键   │
│    col_prefs_section-outsources_v7     │
│  ※ OutsourceVendors.razor 委外单位档案 /outsource-vendors：       │
│    委外单位×委外工段主档（行键 VendorName+SectionName 唯一、│
│    编码 VendorCode WV+4 位自动）、本厂车间 IsWorkshop 行（任工段均可、IsInternal │
│    厂内虚拟发外来源）与外协单位 IsWorkshop=外协 分流。①基本信息组 列=编码(默认隐)│
│    /委外单位名/委外工段(枚举)/本厂(boolean 本厂标是·外协留空)/联系人/联系电话/  │
│    备注/状态(启用·停用 chip)，内联编辑 + ConfirmDialog 删除 + 默认按编码降序；   │
│    ②往来信息组（仿供应商）5 只读统计列=累计委外(单+吨+万)/本年    │
│    委外/本年回收[扣除退回](吨+金额万,金额按重量份额分摊、退回无金额)/委外未回收 │
│    (吨+金额万,净值截0)/本年退回(吨)，页脚合计，全 0 显「—」，② 组数据均靠左（供 │
│    应商页 ② 同样靠左）、默认显示；工具栏「打印选中」(Mode A POST                │
│    api/outsource-vendor/print-list-file)；列                              │
│    偏好键 v4（col_prefs_outsource-vendors_v4）；新建入口 OutsourceVendorCreate.razor│
│    /outsource-vendors/create（先建档后工段委外下拉才可选，供 SectionOutsource 新建│
│    /行内编辑/扫码按行工段过滤取数 GetActiveAsync）                              │
│  ※ OutsourceRecoveries.razor 委外回收：回收信息 隐 数据来源/更新时间；│
│    列偏好键 col_prefs_outsource-recoveries_v2                       │
│  ※ ProcessCardPrint.razor /process-card-print 批次选择列表列序： │
│    「当前规格」列位于「当前生产模式」后（对齐生产批次现执行状态 │
│    组列序）；列偏好键 col_prefs_process_card_print_list_v2            │
│  ※ ProcessCardPrint.razor 格式设置面板区块：按    │
│    Excel 生产工艺卡.xlsm 全量对齐列布局 —— ①「质量要求」区块取消，   │
│    备注2/备注3 并入「批次基本信息」行3；② MES 独有字段一律默认隐藏    │
│    （生产类型/制造状态/创建人/仓库批/来料单位/投料类型/源生产批号/    │
│    原料备注/有效原料支数/有效原料重量/工单号/签订日期/业务员/技术要求/│
│    最小长度/最大长度/总项次数/明细/表面质量/直线度/椭圆度/表检/射线  │
│    探伤）；③ 含 4 列：交态附录（WorkOrder 行2 末）+ 生产模式 内模规/│
│    热处理温度/热处理保温；④ 生产模式基础列 10 列（序号 1..10），工段列  │
│    起号 11、按 StandardWorkDays.DisplayOrder 排至 47；⑤ 区块顺序 │
│    BlockOrder = BatchInfo 1 / Warehouse 2 / WorkOrder 3 / TechReq 4 / │
│    ProcessGroup 5                                                        │
│    「技术要求」区块 BlockKey=TechReq，22 列/3 行，   │
│     位于「工单信息」与「生产模式」之间，工单信息不含 外径/壁厚公差两列；    │
│     数据源=订单技术要求 ProductRequirement，反查不到整体不渲染      │
│  ※ BatchDetail.razor 区块三"批次执行进度"：生产模式横排卡最右端追加│
│    "成品检验"9项组（InspectionItem×9，必检/预角标/日期/检验员/4值，│
│     正式成检为主）；工段卡明细多行化（入缸-出缸/发出-回收/检验4值等）│
└───────────────────────────────────────────────────────────┘
```

### 2.5 质量上下文

```
路由前缀: /quality/furnace, /quality/inspection-patrol, /quality/inspection-records,
         /quality/nonconforming-feedback, /quality/ncr,
         /quality/chemical-analysis, /quality/hardness-test, /quality/grain-size-test,
         /quality/pitting-corrosion-test, /quality/intergranular-corrosion-test,
         /quality/tensile-test, /quality/metallographic-test,
         /quality/flattening-test, /quality/flaring-test,
         /quality/finished-packaging, /quality/ndt-reports,
         /quality/certificates
菜单: 质量管理 → [检验记录, 成品包装, 巡检与自检(子组), 不合格报告, 炉号登记, 理化检测(子组), 无损检验报告, 质量证明书]
      巡检与自检子组: [巡检, 自检]
      理化检测子组: [化学检验, 硬度检验, 晶粒度检验, 点腐蚀检验, 晶间腐蚀检验, 室温拉伸检验, 金相检验, 压扁检验, 扩口检验]
      

┌─ 质量管理 ───────────────────────────────────────────────┐
│                                                           │
│  FurnaceRegistrations.razor       /quality/furnace              [列表页]│
│  FurnaceRegistrationCreate.razor  /quality/furnace/create       [创建页]│
│  ※ 列表页含「照片(N)」列（编辑态点开 QualityTestPhotoDialog│
│     可加/删，非编辑态只读查看）；创建页逐行照片入口（PhotoStageDialog│
│     + ScanPhotoPicker，拍照/相册、自动压缩，≤4 张）                │
│                                                           │
│  InspectionPatrols.razor          /quality/inspection-patrol    [列表页]│
│  InspectionPatrolForm.razor       /quality/inspection-patrol/create [创建页]│
│  InspectionPatrolForm.razor       /quality/inspection-patrol/{Id:int}/edit [编辑页]│
│  InspectionPatrolViewDialog.razor （页面内查看弹窗，含巡检内容/判定/现场处理/照片/打印）│
│                                                           │
│  QualityInspectionRecords.razor    /quality/inspection-records   [列表页：过程检验+成品检验同表]│
│  QualityInspectionRecordCreate.razor /quality/inspection-records/create [创建页：单一列驱动网格，5 组 / 27 列]│
│  ※ 创建页逐行照片入口（PhotoStageDialog + ScanPhotoPicker，   │
│     拍照/相册、自动压缩，提交后按返回 Id 逐张上传）；列表编辑态可加/删│
│  ※ 检验支数默认取所选生产模式「模式末尾」锚点（投料/称重/ │
│     断切/定尺最近者，模式内有断切/定尺取累计）；手改支数后重量按  │
│     锚点单支重等比缩放；成检行：成品单支重×支数                  │
│  InspectionPhotoDialog.razor     （共用照片弹窗：检验记录 补拍·查看·删除，无路由；│
│                                   ⚠️ 文件在 `MES.Blazor/Shared/` 而非 `Pages/Quality/`）│
│                                                           │
│  --- 成品包装模块 ---                                      │
│  FinishedPackagings.razor        /quality/finished-packaging [列表页]      │
│  FinishedPackagingCreate.razor   /quality/finished-packaging/create [创建页]│
│  ※ 一条记录 = 一包；列偏好键 `finished-packaging`、           │
│    `ColumnPrefsVersion="v9"`；页级授权 `QualityView` / 写 `QualityEdit`│
│                                                           │
│  NonconformingFeedbacks.razor     /quality/nonconforming-feedback            [列表页·自检反馈]│
│  NonconformingFeedbackForm.razor  /quality/nonconforming-feedback/create     [创建页·自检反馈]│
│  NonconformingFeedbackForm.razor  /quality/nonconforming-feedback/{Id:int}/edit [编辑页·自检反馈]│
│  ※ 显示名为「自检反馈」（菜单「巡检与自检 → 自检」），路由/类名不变│
│                                                           │
│  Ncrs.razor                      /quality/ncr                     [列表页+待处理双表]│
│  NcrForm.razor                   /quality/ncr/create               [创建页]       │
│  NcrForm.razor                   /quality/ncr/{Id:int}             [详情页]       │
│  ※ 建单/编辑页「生产批号」旁「来源照片」入口：            │
│     NcrSourcePhotoDialog（只读照片弹窗，来源记录无照片  │
│     则不渲染入口）                                         │
│                                                           │
│  --- 理化检测模块 ---                                      │
│  ※ 下述 9 类列表页均含「照片(N)」列（编辑态可加/删、      │
│     非编辑态只读查看），9 个创建页表单内嵌 ScanPhotoPicker        │
│     （拍照/相册双入口、自动压缩、≤4 张）；共用通用附件表          │
│     QualityTestAttachment（TestType + RecordId）                  │
│  ChemicalAnalyses.razor          /quality/chemical-analysis    [列表页]      │
│  ChemicalAnalysisCreate.razor    /quality/chemical-analysis/create [创建页]  │
│  HardnessTests.razor             /quality/hardness-test        [列表页]      │
│  HardnessTestCreate.razor        /quality/hardness-test/create [创建页]      │
│  GrainSizeTests.razor            /quality/grain-size-test      [列表页]      │
│  GrainSizeTestCreate.razor       /quality/grain-size-test/create [创建页]    │
│  PittingCorrosionTests.razor     /quality/pitting-corrosion-test [列表页]    │
│  PittingCorrosionTestCreate.razor /quality/pitting-corrosion-test/create [创建页]│
│  IntergranularCorrosionTests.razor /quality/intergranular-corrosion-test [列表页]│
│  IntergranularCorrosionTestCreate.razor /quality/intergranular-corrosion-test/create [创建页]│
│  TensileTests.razor              /quality/tensile-test         [列表页]      │
│  TensileTestCreate.razor         /quality/tensile-test/create  [创建页]      │
│  MetallographicTests.razor       /quality/metallographic-test  [列表页]      │
│  MetallographicTestCreate.razor  /quality/metallographic-test/create [创建页] │
│  FlatteningTests.razor           /quality/flattening-test      [列表页]      │
│  FlatteningTestCreate.razor      /quality/flattening-test/create [创建页]    │
│  FlaringTests.razor              /quality/flaring-test         [列表页]      │
│  FlaringTestCreate.razor         /quality/flaring-test/create  [创建页]      │
│                                                           │
│  --- 无损检验报告模块 ---                                   │
│  NdtInspectionReports.razor       /quality/ndt-reports       [列表页]      │
│  NdtInspectionReportCreate.razor  /quality/ndt-reports/create [创建页]     │
│  ※ 涡流 / 超声波 14 项技术参数；列偏好键 `ndt-inspection-report`、│
│    `ColumnPrefsVersion="v3"`；页级授权 `QualityView` / 写 `QualityEdit`│
│                                                           │
│  --- 质量证明书模块 ---                                      │
│  Certificates.razor              /quality/certificates        [列表页]      │
│  CertificateCreate.razor         /quality/certificates/create [创建页]      │
│  CertificateDetail.razor         /quality/certificates/{Id:int} [详情页]    │
│  CertificatePrintSettingsDialog.razor  [打印设置对话框，无路由]│
│                                                           │
│  列表页: FurnaceRegistrations, InspectionPatrols,            │
│          QualityInspectionRecords, FinishedPackagings,       │
│          NonconformingFeedbacks, Ncrs,                       │
│          ChemicalAnalyses, HardnessTests, GrainSizeTests,    │
│          PittingCorrosionTests, IntergranularCorrosionTests, │
│          TensileTests, MetallographicTests,                  │
│          FlatteningTests, FlaringTests, NdtInspectionReports,│
│          Certificates                                        │
└───────────────────────────────────────────────────────────┘
```

### 2.6 物料上下文

```
路由前缀: /purchase-orders, /subcontract-orders, /subcontract-return-items, /suppliers,
         /materials/finished-orders（委外制成品）
菜单: 物料管理 → [采购订单, 圆棒穿孔(子组), 委外制成品, 供应商管理]
      圆棒穿孔子组: [圆棒穿孔, 子项查询]

┌─ 物料管理 ───────────────────────────────────────────────┐
│                                                           │
│  PurchaseOrders.razor        /purchase-orders      [列表页+内联编辑]│
│  PurchaseOrderCreate.razor   /purchase-orders/create [创建页]│
│  PurchaseOrderDetail.razor   /purchase-orders/{id:int} [详情页]│
│                                                           │
│  SubcontractOrders.razor     /subcontract-orders   [列表页+内联编辑]│
│  SubcontractOrderCreate.razor /subcontract-orders/create [创建页]│
│  SubcontractOrderDetail.razor /subcontract-orders/{id:int} [详情页]│
│                                                           │
│  SubcontractReturnItems.razor /subcontract-return-items [列表页] │
│                                                           │
│  SubcontractFinishedOrders.razor      /materials/finished-orders [列表页]│
│  SubcontractFinishedOrderCreate.razor /materials/finished-orders/create│
│                                       /materials/finished-orders/{Id:int} [创建/编辑页]│
│                                                           │
│  Suppliers.razor             /suppliers           [列表页]   │
│  SupplierCreate.razor        /suppliers/create    [创建页]   │
│                                                           │
│  列表页: PurchaseOrders, SubcontractOrders, SubcontractReturnItems,│
│          SubcontractFinishedOrders, Suppliers             │
└───────────────────────────────────────────────────────────┘
```


### 2.7 仓库上下文

```
路由前缀: /warehouse, /warehouse/{Code}, /warehouse/monthly-stock,
         /warehouse/inbound, /warehouse/outbound,
         /warehouse/inbound-history, /warehouse/outbound-history
菜单: 仓库管理 → [物料进出存报表, 圆棒库, 荒管库, 半成品库, 余料库,
          成品库（外来成品待检区 / 订单成品区 / 备料成品区 / 成品不合格区）]
      （八库，成品库为三级分组；受托加工库已升为独立一级菜单，见 §2.8）
      

┌─ 仓库管理 ───────────────────────────────────────────────┐
│                                                           │
│  WarehouseInventory.razor     /warehouse          [列表页]   │
│  WarehouseInventory.razor     /warehouse/{Code}   [列表页(复用)]│
│  仓库Code: roundbar(圆棒库)/raw(荒管库)/semi(半成品库)/wip(余料库)      │
│            /external_fg(外来成品待检区)/fg(订单成品区)                    │
│            /fg_stock(备料成品区)/defect(成品不合格区)                  │
│                                                           │
│  WarehouseInbound.razor       /warehouse/inbound  [功能页]   │
│  WarehouseInbound.razor       /warehouse/inbound/{Code} [功能页]│
│    ※ 订单成品区(FG)专有列「附加生产批号」：混包入库登记  │
│      主批号之外的批号及支数，格式「批号:支数」/「批号,支数」  │
│      （支数可空），逗号或分号（全角/半角）分隔；              │
│      列位置紧随「生产批号」之后                               │
│      非 FG 仓库 SetNotApplicable 不显示                       │
│    ※ 库存列表页 /warehouse/{Code} 同列只读展示（紧随生产批号）│
│    ※ 附加批号 / 包装编号服务端仅 FG 写入； │
│      外来成品待检区(EXTERNAL_FG)列表页无专属隐藏 → 两列默认可见但  │
│      值恒空，可经「字段」面板关闭                             │
│    ※ 「来源备注」（G1 组末）与「生产类型」│
│      （G3 组内紧随来料单位）：新建页默认显示，列表页默认隐藏   │
│                                                           │
│  WarehouseOutbound.razor      /warehouse/outbound [功能页]   │
│                                                           │
│  InboundHistory.razor         /warehouse/inbound-history      [列表页]│
│  InboundHistory.razor         /warehouse/inbound-history/{Code}[列表页(复用)]│
│                                                           │
│  OutboundHistory.razor        /warehouse/outbound-history      [列表页]│
│  OutboundHistory.razor        /warehouse/outbound-history/{Code}[列表页(复用)]│
│  MonthlyStock.razor          /warehouse/monthly-stock          [报表页]   │
│  报表页: MonthlyStock│
│  ※ API: InventoryController (api/inventory/monthly-stock-summary) │
│                                                           │
│  列表页: WarehouseInventory, InboundHistory, OutboundHistory │
│  注: Code参数路由复用同一页面文件，仅查询时区分仓库类型       │
└───────────────────────────────────────────────────────────┘
```

### 2.8 受托加工库上下文

```
路由前缀: /entrusted-warehouse/{raw|finished}, /entrusted-warehouse/{raw|finished}/inbound,
         /entrusted-warehouse/{raw|finished}/outbound,
         /entrusted-warehouse/{raw|finished}/inbound-history,
         /entrusted-warehouse/{raw|finished}/outbound-history
菜单: 受托加工库 → [来料区 /entrusted-warehouse/raw, 成品区 /entrusted-warehouse/finished]
      （2026-12-19 新增一级独立菜单：角色档 EntrustedWarehouseViewer/Editor/Full + Admin，
        与自有库存完全隔离；两区共用同一台账表按 Stage 过滤）

┌─ 受托加工库 ─────────────────────────────────────────────┐
│                                                           │
│  EntrustedInventoryRaw.razor      /entrusted-warehouse/raw      [列表页]│
│  EntrustedInventoryFinished.razor /entrusted-warehouse/finished [列表页]│
│      └ 共享组件 Pages/Warehouse/EntrustedInventoryList.razor      │
│        （[Parameter] Stage + HistoryMode；页级 EntrustedWarehouseView）│
│  EntrustedRawInbound.razor / EntrustedFinishedInbound.razor      │
│      /entrusted-warehouse/{raw|finished}/inbound [录入页，EntrustedWarehouseEdit]│
│      └ 共享组件 Pages/Warehouse/EntrustedInbound.razor（列表输入） │
│        来料区按加工单号自动带出物料字段；成品区支持包装编号选填   │
│        带出生产批号/加工单号                                     │
│  EntrustedRawOutbound.razor / EntrustedFinishedOutbound.razor    │
│      /entrusted-warehouse/{raw|finished}/outbound [出库页，EntrustedWarehouseEdit]│
│      └ 共享组件 Pages/Warehouse/EntrustedOutbound.razor（按行选出库类型）│
│        来料区可选：对外料投产 / 未加工转库                       │
│        成品区可选：交付加工品 / 余次料出库 / 未加工退货          │
│  EntrustedRawInboundHistory.razor / EntrustedFinishedInboundHistory.razor│
│      /entrusted-warehouse/{raw|finished}/inbound-history [列表页]│
│      └ 包装复用 `<EntrustedInventoryList Stage="..." HistoryMode="true" />`│
│        （隐藏剩余支数/剩余重量，启内联更正/删除；Title＝「库区 - 入库历史记录查询及更正」）│
│  EntrustedRawOutboundHistory.razor / EntrustedFinishedOutboundHistory.razor│
│      /entrusted-warehouse/{raw|finished}/outbound-history [列表页]│
│      └ 包装复用 `<EntrustedOutboundHistory Stage="..." />`（只读出库历史）│
│      ※ 列表组件 EntrustedInventoryList：4 组列（① 基本信息：台账编号 EntrustedBatchNo│
│        / 加工单号 FullOrderNo SortKey=OrderNo / 委托客户 / 入库类型 / 生产批号〔仅成品区〕│
│        / 入库日期；② 物料信息：来料形态 / 标准牌号 / 工厂牌号 / 规格 / 制造状态 / 制态附录；│
│        ③ 数量重量：入库支数 / 入库重量(kg) / 剩余支数 / 剩余重量(kg)〔HistoryMode 隐藏后两列〕；│
│        ④ 其他：备注 + 审计列默认隐藏）；列偏好键 `entrusted_inventory_{raw|finished}_v2`；│
│        页头按钮：入库历史 / 出库历史 / 来料进库（来料区）或 成品入库（成品区）；│
│        出库筛选开关 + 批量按钮「原料出库(N)」/「交付出库(N)」→ 跳独立出库页；│
│        库存列表只显示仍有结余的台账，历史模式看全部并支持更正/删除      │
│      ※ 出库历史 EntrustedOutboundHistory：列偏好键 `entrusted_outbound_{raw|finished}_v2`，│
│        生产批号列仅成品区显示，出库类型枚举筛选                  │
│                                                           │
│  列表页: EntrustedInventoryRaw, EntrustedInventoryFinished,   │
│          EntrustedRawInboundHistory, EntrustedFinishedInboundHistory,│
│          EntrustedRawOutboundHistory, EntrustedFinishedOutboundHistory│
│  授权: 读/历史 EntrustedWarehouseView、入库/出库页 EntrustedWarehouseEdit、│
│        删除 EntrustedWarehouseDelete                         │
└───────────────────────────────────────────────────────────┘
```

### 2.9 设备上下文

```
路由前缀: /equipment, /repair-orders, /maintenance-orders, /inspection-records
菜单: 设备管理 → [设备台账, 维修记录, 保养记录, 点检记录]

┌─ 设备管理 ───────────────────────────────────────────────┐
│                                                           │
│  Equipments.razor            /equipment          [列表页]   │
│  EquipmentCreate.razor       /equipment/create   [创建页]   │
│                                                           │
│  RepairOrders.razor          /repair-orders      [列表页]   │
│  RepairOrderCreate.razor     /repair-orders/create [创建页] │
│                                                           │
│  MaintenanceOrders.razor     /maintenance-orders [列表页]   │
│  MaintenanceOrderCreate.razor /maintenance-orders/create [创建页]│
│                                                           │
│  InspectionRecords.razor     /inspection-records [列表页]   │
│  InspectionRecordCreate.razor /inspection-records/create [创建页]│
│                                                           │
│  列表页: Equipments, RepairOrders, MaintenanceOrders,      │
│          InspectionRecords                                  │
└───────────────────────────────────────────────────────────┘
```

> **维修记录报修照片**：列表页 `RepairOrders.razor` 含「照片」列（`N/4` 按钮 → `RepairOrderPhotoDialog`，可补传/删除）；新建页 `RepairOrderCreate.razor` 每行「照片」为行内暂存（`RepairOrderPhotoStageDialog`，保存拿到 Id 后逐张上传）。详见《设备上下文详细设计》。
> **⚠️ 授权口径**
> | 域 | 页面 | 页面级授权 |
> |---|---|---|
> | 设备管理 | `/equipment`、`/equipment/create`、`/inspection-records`、`/inspection-records/create`、`/maintenance-orders`、`/maintenance-orders/create` | 读 `EquipmentView`／写 `EquipmentEdit`／删 `EquipmentDelete`（**仍受控**） |
> | **设备维修** | `/repair-orders`、`/repair-orders/create`（+ §2.13 的 `/repair-execute`） | **仅需登录 `[Authorize]`** |
> 后端 `api/repair-order` 11 个业务端点 + **4 个报修照片附件端点**同步放开；维修建单页设备下拉改走 `GET api/equipment/options`（仅登录、精简 DTO），`GET api/equipment/all` 保持 `EquipmentView` 不放宽。详见 `docs/03_安全设计.md` §3.5「仅需登录链路边界」。

### 2.10 产品标准上下文

```
路由前缀: /standard-registers, /grade-mappings, /grade-chemical-compositions, /grade-physical-properties, /sub-standard-quick-views, /standard-inspection-requirements, /factory-inspection-requirements, /chemical-composition, /chemical-validate
菜单: 产品标准 → [标准号列表, 标准号检验项要求, 子标准速览, 标准牌号化学成分, 牌号物理性能, 工厂牌号对照, 工厂检验项要求, 工厂牌号化学成分, 工厂牌号化分验证]（共 9 项，顺序与 `AppMenu.cs` 一致）

┌─ 产品标准 ───────────────────────────────────────────────┐
│                                                           │
│  StandardRegisters.razor          /standard-registers          [列表页]     │
│  StandardRegisterDetail.razor     /standard-registers/create   [创建页]    │
│  StandardRegisterDetail.razor     /standard-registers/{Id:int} [详情页]    │
│                                                           │
│  GradeMappings.razor              /grade-mappings              [列表页+内联编辑]│
│  GradeMappingCreate.razor         /grade-mappings/create       [创建页]    │
│                                                           │
│  GradeChemicalCompositions.razor     /grade-chemical-compositions     [列表页+内联编辑]│
│  GradeChemicalCompositionCreate.razor /grade-chemical-compositions/create [创建页]│
│                                                           │
│  GradePhysicalProperties.razor       /grade-physical-properties     [列表页+内联编辑]│
│  GradePhysicalPropertyCreate.razor   /grade-physical-properties/create [创建页]│
│                                                           │
│  SubStandardQuickViews.razor         /sub-standard-quick-views     [列表页]     │
│  SubStandardQuickViewCreate.razor    /sub-standard-quick-views/create [创建页]  │
│                                                           │
│  StandardInspectionRequirements.razor  /standard-inspection-requirements [列表页]  │
│  StandardInspectionRequirementCreate.razor /standard-inspection-requirements/create [创建页]│
│                                                           │
│  FactoryInspectionRequirements.razor   /factory-inspection-requirements [列表页+内联编辑]│
│  FactoryInspectionRequirementCreate.razor /factory-inspection-requirements/create [创建页]│
│                                                           │
│  ChemicalCompositions.razor       /chemical-composition  [列表页]  │
│  ChemicalCompositionCreate.razor  /chemical-composition/create [创建页]  │
│                                                           │
│  ChemicalValidationRules.razor    /chemical-validate     [列表页]  │
│  ChemicalValidationRuleCreate.razor /chemical-validate/create [创建页]  │
│                                                           │
│  列表页: StandardRegisters, StandardInspectionRequirements, │
│          FactoryInspectionRequirements, GradeMappings,      │
│          GradeChemicalCompositions, GradePhysicalProperties,│
│          SubStandardQuickViews, ChemicalCompositions,      │
│          ChemicalValidationRules                           │
│  ※ StandardRegisterDetail 双模式：Id=0 创建，Id>0 查看/编辑│
│  ※ 详情页含子项目内联表格（StandardRegisterItem）           │
│  ※ StandardRegister Save/SaveItem 返回 int（Id），防子项 SeqNo 重复创建 │
│  ※ GradeChemicalCompositions/GradePhysicalProperties 按     │
│     StandardGrade+Category 纯逻辑关联                       │
│  ※ StandardInspectionRequirements/SubStandardQuickViews      │
│     全列筛选（23 列 ExcelFilter）                           │
│  ※ GradeChemicalCompositions/GradePhysicalProperties         │
│     全列筛选（17列/12列 ExcelFilter）                       │
│  ※ FactoryInspectionRequirements：29 检验字段              │
│     内联编辑 + 打印；作为订单技术要求默认值数据源（40 检验字段）│
└───────────────────────────────────────────────────────────┘
```

### 2.11 配置上下文

```
路由前缀: /section-paragraph-config-settings, /standard-work-days, /process-definitions, /enum-display-definitions, /dict-value-definitions, /config-parameters, /attachment-retention, /cold-roll-capacities, /cold-roll-machine-configs, /section-standard-days, /process-cycle-default, /daily-output-estimates, /work-calendar
菜单: 生产参数 → [周期-工段天数, 周期-默认天数, 周期-规格日产预估, 周期-工作日历, 排程-冷轧产能档案, 排程-冷轧机台数, 排程-产能均衡]；
      系统参数 → [结构-生产模式, 结构-工段, 系统-字典, 系统-枚举, 系统-全局参数, 系统-附件保留期]；
      扫码操作 → [报工扫码, 设备扫码报维修]
分组依据：**结构- / 系统-** = 定型后基本不再改动（仅行政配置）；**周期- / 排程-** = 决定工单基本生产周期/排产产能、现场可按实际产能调整 → 统一归「生产参数」组。

┌─ 系统参数（ConfigurationViewer/Editor/Full）────────────────┐
│                                                           │
│  ProcessDefinitions.razor           /process-definitions              [结构-生产模式｜列表页+内联编辑]│
│  StandardWorkDays.razor              /standard-work-days                [结构-工段｜列表页+内联编辑]│
│    ※ 「标准天数」在「周期-工段天数」页维护，本页不显示 │
│  DictValueDefinitions.razor          /dict-value-definitions           [系统-字典｜列表页+内联编辑]│
│  EnumDisplayDefinitions.razor        /enum-display-definitions         [系统-枚举｜列表页+内联编辑]│
│  ConfigParameters.razor             /config-parameters                [系统-全局参数｜列表页+内联编辑]│
│  AttachmentRetentionConfig.razor     /attachment-retention              [系统-附件保留期｜单表单行编辑]│
│    ※ 启用开关 / 每批删除行数 / 4 类附件保留年限（≤0 = 该表不清理）│
└───────────────────────────────────────────────────────────┘

┌─ 生产参数──────────┐
│  SectionStandardDays.razor           /section-standard-days            [周期-工段天数｜列表页+内联编辑]│
│    ※ 只列「结构-工段」中**已启用**的工段；数据源 SectionStandardDays │
│  ProcessCycleDefault.razor          /process-cycle-default            [周期-默认天数｜单表单行编辑]│
│    ※ 库存使用（天）/ 库料改制·无工时（天）/ **缓冲天数（天）** / **检验固定天数（天）** │
│  DailyOutputEstimates.razor         /daily-output-estimates           [周期-规格日产预估｜列表页+内联编辑]│
│  WorkCalendar.razor                 /work-calendar                   [周期-工作日历｜月历网格+点击切换]│
│    ※ 逐日维护「是否工作日」（默认周日休息，可改上班/休息）， │
│      预计完成日 / 理论截止投料日按工作日折算；保存后全量刷新读模型           │
│  ColdRollCapacities.razor            /cold-roll-capacities             [排程-冷轧产能档案｜列表页+内联编辑]│
│    ※ 页级授权 `ProductionParamView`        │
│  ColdRollMachineConfigs.razor       /cold-roll-machine-configs        [排程-冷轧机台数｜列表页+内联编辑]│
│    ※ 沿用并集策略 `ColdRollMachineConfigView/Edit/Delete` │
│      （Configuration ∪ ProductionParam ∪ Scheduling ∪ Report，冷轧排程页内嵌维护入口仍可用）│
│  SectionParagraphConfigSettings.razor /section-paragraph-config-settings [排程-产能均衡｜3类配置驱动自动生成+Tab筛选+仅参数可编辑]│
│    ※ 页面标题「产能均衡配置」； │
│      路由 / 表名 / API / 实体 Key 不变；页级授权 `ProductionParamView`      │
│  注: 本组改动直接影响工量/工艺周期计算结果，现场可按实际产能调整           │
└───────────────────────────────────────────────────────────┘
```

### 2.12 基础资料

```
路由前缀: /workstations, /employees, /workshop-areas
菜单: 基础资料 → [工位管理, 员工管理, 区域车间]
     （独立主菜单，位于系统参数上方；档位 BasicDataViewer/Editor/Full + Admin）
     定位：日常可持续维护的主数据档案；与「系统参数」分工 —— 系统参数倾向定型后不再改动。

┌─ 基础资料 ─────────────────────────────────────────────────────────────────┐
│  Workstations.razor                  /workstations                    [列表页+内联编辑]│
│  Employees.razor                     /employees                       [列表页+内联编辑]│
│  WorkshopAreas.razor                 /workshop-areas                  [列表页+内联编辑]│
│                                                                              │
│ 列表页: Workstations, Employees, WorkshopAreas                               │
│ 注: 页级授权 = BasicDataView / 按钮 BasicDataEdit / 删除 BasicDataDelete；   │
│     `api/employee/list` 与 `api/employee/{code}` 有意保持「仅需登录」——       │
│     扫码报工/生产记录等生产侧流程共用该读端点。                                │
└──────────────────────────────────────────────────────────────────────────────┘
```

### 2.13 其他页

```
┌─ 其他 ────────────────────────────────────────────────────┐
│                                                           │
│  Index.razor               /                  [首页看板+入口]│
│  Login.razor               /login             [登录页]       │
│  DataExchange.razor        /data-exchange     [数据工具]     │
│  ScanExecute.razor         /mobile-report     [报工扫码：扫/选工位（按员工工段/职责过滤）→ 动作：普通报工 / 入缸·出缸 / 委外发出·回收 / 轧拉坯称重 / 巡检 / 自检（入缸·出缸、委外发出·回收 共用二维码时先选动作，出缸/委外回收需选待完工记录，称重需选可称重生产模式）；支持照片上传（单条≤4 张，自动压缩）；普通报工建议支数/重量走「支数锚点」模型；@attribute [Authorize] 仅需登录]│
│  RepairExecute.razor       /repair-execute    [设备扫码报维修，仅需登录]│
│  Admin/Users.razor         /admin/users         [用户管理]    │
│                                                           │
│ 首页看板：桌面上下堆叠三卡(各约半屏宽居中)；手机上下堆叠三卡  │
│   常用入口 + 订单进度查询 + 生产批次进度查询│
│ 导航栏：左侧 MudNavMenu 树形导航（**260px 宽**，容纳三级菜单 7 字不换行；
│        单一数据源 AppMenu.Root，顺序如下）
│ 首页
│ ▸ 报表总览
│ ▸ 订单管理 → 订单列表 / 受托加工登记 / 客户管理
│ ▸ 工单管理 → 工单生成 / 工单用料 / 工单需求调整 / 工单执行现况 / 定尺单定尺现况
│ ▸ 物料管理 → 采购订单 / 圆棒穿孔（圆棒穿孔 / 子项查询）/ 委外制成品 / 供应商管理
│ ▾ 仓库管理（3 级嵌套）
│    物料进出存报表
│    圆棒库 / 荒管库 / 半成品库 / 余料库
│    ▾ 成品库 → 外来成品待检区 / 订单成品区 / 备料成品区 / 成品不合格区
│ ▸ 受托加工库 → 来料区 / 成品区
│ ▸ 计划排程 → 工单排程 / 冷轧排程 / 生产执行计划
│ ▸ 生产执行 → 生产批次 / 生产记录 / 轧拉坯称重 / 工段委外 / 委外单位管理
│ ▾ 质量管理（3 级嵌套）
│    检验记录 / 成品包装
│    ▾ 巡检与自检 → 巡检 / 自检
│    不合格报告
│    炉号登记
│    ▾ 理化检测 → 化学 / 硬度 / 晶粒度 / 点腐蚀 / 晶间腐蚀 / 室温拉伸 / 金相 / 压扁 / 扩口
│    无损检验报告
│    质量证明书
│ ▸ 设备管理 → 设备台账 / 维修记录 / 保养记录 / 点检记录
│ ▸ 产品标准 → 标准号列表 / 标准号检验项要求 / 子标准速览 /
│              标准牌号化学成分 / 牌号物理性能 / 工厂牌号对照 /
│              工厂检验项要求 / 工厂牌号化学成分 / 工厂牌号化分验证
│ ▸ 基础资料 → 工位管理 / 员工管理 / 区域车间
│ ▸ 生产参数 → 周期-工段天数 / 周期-默认天数 / 周期-规格日产预估 / 周期-工作日历 /
│            排程-冷轧产能档案 / 排程-冷轧机台数 / 排程-产能均衡
│ ▸ 系统参数 → 结构-生产模式 / 结构-工段 /
│            系统-字典 / 系统-枚举 / 系统-全局参数 / 系统-附件保留期
│ ▸ 扫码操作 → 报工扫码 / 设备扫码报维修
│ ▸ 数据工具
│ 用户管理
│                                                           │
└───────────────────────────────────────────────────────────┘
```

---

## 3. 列表页完整清单（需检查加载/排序/筛选）

共 **75 个列表页**，采用 `ServerData` + `ExcelFilter` 模式：

| # | 页面文件 | 路由 | 上下文 | 内联编辑 | 备注 |
|---|---------|------|-------|---------|------|
| 1 | Orders.razor | /orders | 订单 | ✅ | 列分组 3 组（基本信息 / 订单确认 / 订单执行）；基本信息默认只显 订单号/签订日期/业务员/客户简称/交期截止/订单总重量/含项次数，其余默认隐藏；ExcelFilter + 分组标题栏 + 搜索栏 3 组（模糊搜索 + 签订日期 + 交货日期）；汇总卡统一在报表总览「业务总况」Tab；页面标题=订单列表 |
| 2 | Customers.razor | /customers | 订单 | ✅（①组档案列内联） | 列分组 2 组 + 底部合计 + 完整打印：① 基本信息（默认显 业务员/最终用户/状态，其余默认隐藏，内联编辑）；② 往来信息（8 只读统计列，按「业务员+客户简称」聚合，显示为 X单/吨/万，不可排序筛选）；底部合计=②组数值列页内合计；打印选中=Mode A 含统计列；`ColumnPrefsVersion=v5` |
| 3 | GradeMappings.razor | /grade-mappings | 产品标准 | | |
| 4 | WorkOrders.razor | /workorders | 工单 | ✅ | 默认隐藏 次号/客户简称/钢管制造；列含 标准牌号 / 交态附录 / 壁厚类型 / 合项次 / 单类（枚举筛选，`DisplayHelper.GetWallThicknessTypeText` / `GetPipeUnitClassText`）；列偏好键 `col_prefs_workorders_v5`；`Shared/WorkOrderInfoCard.razor`（工单详情复用）同步；工单生成页无生成结果表 |
| 5 | MaterialPlanOverview.razor | /material-plan-overview | 工单 | | 列表页 + 「待投料量汇总」卡片：矩阵与报表总览 Tab3「原料需求」同源（`RawMaterialLockMatrixRows.SplitRows`：待投料 6 行 / 成购 4 行 `PurchaseMatrixRowIndices`，「完善用料·部分采购」仅成购矩阵渲染；成购行号 `Array.IndexOf`）；格点击联动工单列表（伪键 `ApplyMaterialPlanLinkFilter`；执行档两伪键不排除单一成品采购；成购行传伪键 + `purchaseOnly`）；原料侧未购 = 三档未购 − 成品未购，不变式「原料侧未购 + 在途 + 成品未购 + 成品在途 ≡ 原料未至」；「在途量」>0 可点 → `Shared/InTransitDetailDialog`（`GET api/workorder/in-transit-details`）；列含 批次料状态 / 批次料流转比 / 核查-用投料 / 非计划-投料 / 非计划-待投 / 计划料-投料 / 计划料-被挪用 / `NonBatchFlowRatio`（委外制成比 + 备料出库工单比）；关注→执行阶段、计划性→紧急性；组 GroupKey 投料执行实况=3 / 用料计划=4；标准牌号/交态附录/壁厚类型默认隐藏；列偏好 `materialPlanOverview_v19` |
| 6 | **Batches.razor** | /batches | 生产执行 | | ✅ 已过规范检查；顶部拆分告警通知（`GET api/batch/split-alerts`，初始化 + 2 分钟轮询，不可关闭） |
| 7 | **ProductionRecords.razor** | /production-records | 生产执行 | ✅ | 列分组 3 组（执行信息 / 产出数据 / 酸洗去油完工信息）+ ExcelFilter + 内联编辑 + 分组标题栏；操作列拆「操作」+「完工」两列；「定尺子表」弹窗可增删改定尺行（`PUT api/production-record/{id}/cut-lines`，长度校验按工单/订单定尺集合分档，见 `GET api/production-record/order-fixed-lengths`）；近日/月度生产量数据两卡按「工段+生产模式」拆行（含生产模式列）；设备候选受控下拉（`GET api/equipment/options` 经 `EquipmentCandidateHelper` 按关联工段/生产模式过滤）；列偏好版本 v8 |
| 8 | **SectionOutsources.razor** | /section-outsources | 生产执行 | | 委外信息组含 计价单位/单价/总价 三列（默认隐藏，厂内行禁用留空）；委外单位列=档案下拉驱动（按行工段过滤取 active 档案）；IsInternal 只读派生；列偏好键 `col_prefs_section-outsources_v7` |
| 9 | **OutsourceRecoveries.razor** | /outsource-recoveries | 生产执行 | | 默认列显隐：回收信息 隐 数据来源/更新时间（列偏好键 `col_prefs_outsource-recoveries_v2`） |
| 12 | FurnaceRegistrations.razor | /quality/furnace | 质量 | | 更新日期 默认隐藏（列偏好键 `col_prefs_furnace-registration_v2`） |
| 13 | ChemicalCompositions.razor | /chemical-composition | 产品标准 | | |
| 14 | ChemicalValidationRules.razor | /chemical-validate | 产品标准 | | |
| 15 | **QualityInspectionRecords.razor** | /quality/inspection-records | 质量 | | 过程检验（`SectionName=表检`）与成品检验（`SectionName=InspectionItem`）合并同表；31 列 7 组、默认显 24 列；G4「不合格状况」保留 让步支数 / 让步说明 / 严重次品支 / 次品情况描述（单值口径）；含备注列；内联编辑 17 字段；照片列（每条≤4 张）+「打印选中」/「打印选中单据」；新建页 `/quality/inspection-records/create` 26 列 6 组；设备候选取 `GET api/equipment/options`（`EquipmentCandidateHelper` 过滤）；列偏好键 `final-inspection`、`ColumnPrefsVersion=v15` |
| 18 | Equipments.razor | /equipment | 设备 | | |
| 19 | RepairOrders.razor | /repair-orders | 设备 | | （`Key=Photos`，归「报修内容」组，宽 90）：只读 `N/4` 按钮开 `RepairOrderPhotoDialog`（补传/删除，关闭后重载刷新张数）；编辑态仍可补传；**PDF 打印排除该列**；列偏好键 `col_prefs_repair-orders_v4`（`ColumnPrefsVersion="v4"`） |
| 20 | MaintenanceOrders.razor | /maintenance-orders | 设备 | | |
| 21 | InspectionRecords.razor | /inspection-records | 设备 | | |
| 22 | PurchaseOrders.razor | /purchase-orders | 物料 | ✅ | |
| 23 | SubcontractOrders.razor | /subcontract-orders | 物料 | ✅ | |
| 24 | Suppliers.razor | /suppliers | 物料 | | |
| 25 | WarehouseInventory.razor | /warehouse | 仓库 | | Code复用 |
| 27 | InboundHistory.razor | /warehouse/inbound-history | 仓库 | | Code复用 |
| 28 | OutboundHistory.razor | /warehouse/outbound-history | 仓库 | | Code复用 |
| 29 | WorkOrderExecution.razor | /workorder-execution | 工单 | | ✅ 已过规范检查；列分组 17 组（G1-G17）+ 复选框列 + 打印选中/打印全部 + 分组标题栏 + 底部聚合行；标准牌号/交态附录/壁厚类型默认隐藏（可排序/筛选/模糊，关联子查询回查 `WorkOrder`）；关注→执行阶段、计划性→紧急性；`ColumnLayoutVersion=v29` |
| 31 | Ncrs.razor | /quality/ncr | 质量 | | 列表页 + 分页汇总；「待处理批次」卡片分两节：待处理批次(巡检自检)〔来源/反馈时间/生产批号/工单号/工段/问题描述/现场处理/操作〕、待处理批次(检验记录)〔来源/反馈时间/生产批号/工单号/工段/次品情况描述/次品·总检/操作〕；两表的「生产批号」走「批次执行进度」弹窗（`ProgressLink` Batch）、「工单号」走「工单进度树」（`ProgressLink` WorkOrder，`SalesOrderNo` 由 `NcrPendingCheckDto.SalesOrderNo` 回填），行尾「操作」列 `AddCircle` 按钮 → `CreateFromPending` 建单页；待处理为记录级口径（定位键 6 段含检验记录 Id）；忽略 = 建单页 G1 标题右侧按钮落 `NcrStatus.Ignored`（同组 `SourceGroupKey` 永久不再列出，排重不看状态）；G1 问题反馈组 12 列，新增「来源」「工段」「现场处理」「照片」（`Key=Photos`，弹只读 `NcrSourcePhotoDialog`）；建单/编辑页含「来源照片」入口、G4 行序与标签统一、反馈人显示去工号（`FormatPersonName`）；总列数 37 列、列偏好键 `col_prefs_ncrs_v6`；详见 `质量管理模块详细设计.md` |
| 31.1 | NonconformingFeedbacks.razor | /quality/nonconforming-feedback | 质量 | | 上游登记单（只登记问题+照片、不做处置、不带处理状态；「已处理」= 是否已生成 Ncr）；标准列表页（服务端分页 / 全字段排序 / 模糊搜索 / 反馈日期区间 / ExcelFilter）；13 列、默认显 11 列（隐藏 数据来源/更新时间），含「现场处理」`OnSiteAction`（模糊搜索覆盖）；操作=查看（照片弹窗 `NonconformingFeedbackViewDialog`，可打印单条 PDF）+ 编辑 + 删除（ConfirmDialog，连附件清理）；列偏好键 `col_prefs_quality_nonconforming_feedback_v1`、版本 v6；菜单：质量管理 → 巡检与自检 → 自检 |
| 31.2 | InspectionPatrols.razor | /quality/inspection-patrol | 质量 | | 巡检列表页；16 列、默认显 14 列（隐藏 数据来源/更新时间）；操作=查看（`InspectionPatrolViewDialog`：全字段 + 明细表 + 照片 + 打印单条 PDF）+ 编辑 + 「是否闭环」切换（仅涉及整改行）+ 删除（连附件清理）；新建/编辑页 `/quality/inspection-patrol/create` 与 `/{Id:int}/edit`（明细一对多动态行、整改块条件渲染、在产单位/车间候选=区域车间字典∪委外单位且可手填、巡检人档案下拉可手输、巡检/整改照片各≤9 张） |
| 32 | OrderDemandAdjustment.razor | /workorders-demand-adjustment | 工单 | ✅ | 内联编辑催单/分批/暂停开关及调整备注；标准牌号/交态附录/壁厚类型默认隐藏（可排序/筛选/模糊）；`ResolvePrintValue` 同步 |
| 34 | StandardWorkDays.razor | /standard-work-days | 系统参数 | ✅ | 查改一体表（「结构-工段」）；（工段为预置集合 39 槽位（32 生产工段 + 7 检验项槽位），值存固定列，新增无法落值；删除后不可恢复）—— 改名为既有备用槽位（备用1 / 烘烤〔原备用2，2026-12-11 转用〕/ 备用3 / 备用4）启用新工段唯一通道，停用即隐藏可恢复；（本页仅保留 名称/排序/启停/备注） |
| 35 | ConfigParameters.razor | /config-parameters | 系统参数 | ✅ | 查改一体表 |
| 35.2 | AttachmentRetentionConfig.razor | /attachment-retention | 系统参数 | ✅ | 「系统-附件保留期」：单表单行编辑，字段=启用过期清理 / 每批删除行数（默认 200）/ 生产记录照片年 / 检验记录照片年 / 巡检照片年 / 自检反馈照片年 / 轧拉坯称重照片年 / 备注（年限≤0=该表不清理）；保存即生效（Hangfire `cleanup-expired-attachments` 每日 03:10 直读首行）；页级 `ConfigurationView`、保存 `ConfigurationEdit` |
| 35.1 | SectionStandardDays.razor | /section-standard-days | 生产参数 | ✅ | （「周期-工段天数」，菜单归「生产参数」）：查改一体表，只列「结构-工段」中已启用工段（`GET api/section-standard-day/list` 按 `DisplayOrder` 排序）；`ColumnPrefsVersion="v1"`；页级授权 `ProductionParamView` |
| 40 | WorkOrderSchedules.razor | /scheduling-plans | 计划排程 | | LEFT JOIN 实时查询模式（WorkOrderExecutionSummary + WorkOrderPlan 薄表），G15 内联编辑 + 计划安排按钮 + 客户简称默认隐藏（列偏好键 `col_prefs_workorderschedules_v5`） |
| 41 | DailyOutputEstimates.razor | /daily-output-estimates | 生产参数 | ✅ | 查改一体表 |
| 42 | Workstations.razor | /workstations | 基础资料 | ✅ | 查改一体表 |
| 43 | Employees.razor | /employees | 基础资料 | ✅ | 查改一体表（列偏好 v7）；「部门（岗位类别）」「岗位」自由文本直存；含工段/生产模式/报工职责等字段 |
| 43.1 | WorkshopAreas.razor | /workshop-areas | 基础资料 | ✅ | 「区域车间」名称/备注/启用 三列查改一体表（内联编辑 + 列显隐 + ExcelFilter + 模糊搜索 + PageState，`ColumnPrefsVersion="v1"`）；存储复用 `DictValueDefinitions`（`DictKey="WorkshopArea"`），走 `api/workshop-area`；页级 `BasicDataView` / 编辑 `BasicDataEdit` / 删除 `BasicDataDelete`；`options` 仅需登录，供巡检、设备区域、委外本厂模式共用 |
| 44 | ColdRollPlans.razor | /cold-roll-plans | 计划排程 | | 冷轧按规格维度聚合时间桶分布计划 + 简化/明细视图切换 + 打印 + 排程编辑模式（4 列：在轧要求 CompletionType / 待轧要求 RollType / 待轧单位或设备 SchedMachineNo / 单机单日量 DailyOutput）；右上角排机估算折叠表（4 行×5 列，懒加载，可打印）+ 排程建议折叠卡片（三步决策 优先急锁定→流转保底→产能平衡，「一键采用建议」走 save-all 全量同步）；搜索栏 + ExcelFilter |
| 45 | BatchPlans.razor | /batch-plans | 计划排程 | | 全量加载 Items 模式；「生产批号」可点开「批次执行进度」弹窗（`BatchProgressDialog`，需 `BatchView` 角色，无权限纯文本）；工段筛选 Tab 配置驱动；G11/G13 列改「目标生产模式 / 工段 / 执行规格」（目标序反套）；「产检负荷」卡行=启用生产模式（6 档紧急性+无 / 主工段待在产 / 累加待在产 / 预产天数，50↔60、20↔30 合并产能池同值；懒加载 + 折叠 + 可打印，`GET api/production-overview/inspection-load`）；表检按流水线解析；近日生产量数据按「工段+生产模式」拆行，行可按「工段+生产模式」点击筛选（与生产记录页同名卡片同款：仅显匹配行、合计行按可见行前端重算、筛选 Chips 可清除、无匹配显「暂无数据」并自动重置） |
| 47 | StandardRegisters.razor | /standard-registers | 产品标准 | | ExcelFilter 列筛选 + RenderCell 模板 + FooterContent 分页汇总 + 导航至详情页；Save/SaveItem 返回 Id 防 SeqNo 重复 |
| 48 | GradeChemicalCompositions.razor | /grade-chemical-compositions | 产品标准 | ✅ | 15元素内联编辑 + 全列ExcelFilter(17列) + 列显隐 |
| 49 | GradePhysicalProperties.razor | /grade-physical-properties | 产品标准 | ✅ | 12物理性能字段内联编辑 + 全列ExcelFilter(12列) + 列显隐 |
| 50 | SubStandardQuickViews.razor | /sub-standard-quick-views | 产品标准 | | 全列ExcelFilter(23列)，按标准号快速查看24项检验项目引用标准 |
| 51 | StandardInspectionRequirements.razor | /standard-inspection-requirements | 产品标准 | ✅ | 全列ExcelFilter(23列)，标准号检验项要求+内联编辑 |
| 52 | FactoryInspectionRequirements.razor | /factory-inspection-requirements | 产品标准 | ✅ | 工厂检验项要求，全列ExcelFilter(41列)，40检验字段内联编辑 + 打印（选中+全部）； |
| 53 | ChemicalAnalyses.razor | /quality/chemical-analysis | 质量 | | 理化检测-化学分析；更新日期 默认隐藏（列偏好键 `col_prefs_chemical-analysis_v3`） |
| 54 | HardnessTests.razor | /quality/hardness-test | 质量 | | 理化检测-硬度检验；更新日期 默认隐藏（列偏好键 `col_prefs_hardness-test_v2`） |
| 55 | GrainSizeTests.razor | /quality/grain-size-test | 质量 | | 理化检测-晶粒度检验；更新日期 默认隐藏（列偏好键 `col_prefs_grain-size-test_v2`） |
| 56 | PittingCorrosionTests.razor | /quality/pitting-corrosion-test | 质量 | | 理化检测-点腐蚀检验；更新日期 默认隐藏（列偏好键 `col_prefs_pitting-corrosion-test_v2`） |
| 57 | IntergranularCorrosionTests.razor | /quality/intergranular-corrosion-test | 质量 | | 理化检测-晶间腐蚀检验；更新日期 默认隐藏（列偏好键 `col_prefs_intergranular-corrosion-test_v2`） |
| 58 | TensileTests.razor | /quality/tensile-test | 质量 | | 理化检测-室温拉伸检验；更新日期 默认隐藏（列偏好键 `col_prefs_tensile-test_v2`） |
| 59 | MetallographicTests.razor | /quality/metallographic-test | 质量 | | 理化检测-金相检验；更新日期 默认隐藏（列偏好键 `col_prefs_metallographic-test_v2`） |
| 60 | FlatteningTests.razor | /quality/flattening-test | 质量 | | 理化检测-压扁检验；更新日期 默认隐藏（列偏好键 `col_prefs_flattening-test_v2`） |
| 61 | FlaringTests.razor | /quality/flaring-test | 质量 | | 理化检测-扩口检验；更新日期 默认隐藏（列偏好键 `col_prefs_flaring-test_v2`） |
| 64 | Certificates.razor | /quality/certificates | 质量 | | 质量证明书列表页（打印选中/打印全部 + 打印设置对话框：打印版式/字段布局） |
| 66 | SubcontractReturnItems.razor | /subcontract-return-items | 物料 | | 委外子项查询；复选框列 + 打印选中 + ExcelFilter；顶部折叠表「圆钢待穿孔实时数据」工单号改走 `ProgressLink`（工单进度树，`SalesOrderNo` 取自 `SubcontractPiercingPendingDto.SalesOrderNo`）、行尾「操作」列 `AddCircle` 按钮 → `/subcontract-orders/create`；25 列 3 组：G1 委外信息 15 列（委外单号/序号 `SortKey=sequence` 可排序/供应商/下单日期/来源工单号/牌号/规格/单重/需求支数/需求重量/计价单位·加工单价·加工金额（默认隐藏）/要求到货日/委外备注（默认隐藏））、G2 工单实时关注 4 列、G3 执行状态 6 列（执行状态/截止回收日/回收支数/回收重量/退货量/强制完成）；执行状态 4 档（已发出/部分收回/已完成/超量到货）；服务端分页 |
| 67 | FixedLengthWorkOrderView.razor | /fixed-length-work-order-view | 工单 | | 定尺工单联通视图，工单级按长度实时聚合 + 分组标题栏 + 分页汇总；默认隐藏 G3 成品切割/G4 成检数据/G5 成品入库 三组及 客户简称/订单日期；标准牌号/交态附录/壁厚类型默认隐藏；纯客户端页（本地排序/筛选/模糊/列显隐），Keyword / GetFilterValue / 排序 switch / ResolvePrintValue / GetRawPropertyValue 五处同步；后端 `FixedLengthWorkOrderService` 按工单号回查源 `WorkOrder` |
| 68 | SectionParagraphConfigSettings.razor | /section-paragraph-config-settings | 生产参数 | ✅ | **排程-产能均衡**3类配置驱动自动生成：冷轧拔/普通工段/检验，段落仅参数可编辑，Tab 筛选 |
| 70 | ProcessDefinitions.razor | /process-definitions | 系统参数 | ✅ | **结构-生产模式** |
| 71 | EnumDisplayDefinitions.razor | /enum-display-definitions | 系统参数 | ✅ | **系统-枚举** |
| 72 | DictValueDefinitions.razor | /dict-value-definitions | 系统参数 | ✅ | **系统-字典** |
| 73 | ColdRollCapacities.razor | /cold-roll-capacities | 生产参数 | | **排程-冷轧产能档案**（四维 ProcessType/BilletSpec/RollingSpec/ProductStatus 唯一），查改一体表；排程建议产能平衡输入 |
| 74 | ColdRollMachineConfigs.razor | /cold-roll-machine-configs | 生产参数 | | **排程-冷轧机台数**（ProcessType 唯一），查改一体表；排程建议产能平衡输入（方式A兜底 daily） |
| 88 | **OutsourceVendors.razor** | /outsource-vendors | 生产执行 | ✅ | 委外单位档案主档页：委外单位×委外工段 唯一，编码 `VendorCode` WV+4 位自动（默认隐）；列=编码/委外单位/委外单位全称（默认显）/委外工段/本厂外协 MudSwitch（本厂可挂任意工段）/联系人/联系电话/备注/状态 + ②往来信息组 5 只读统计列（累计委外/本年委外/本年回收/委外未回收/本年退回，全 0 显「—」）；内联编辑 + ConfirmDialog 删除；服务端分页 + ExcelFilter + 排序 + 模糊搜索 + 默认按编码降序 + 方向键导航；①组列偏好键 `col_prefs_outsource-vendors_v4`；新建页 `OutsourceVendorCreate.razor` `/outsource-vendors/create`；供工段委外按行工段过滤取数（`GetActiveAsync`），未建档不可选 |
| 89 | **BatchWeighings.razor** | /batch-weighings | 生产执行 | ✅ | 表检后、下个生产模式变形前的人工点支数 + 整包称重，落库挂「下个生产模式」（`ProcessGroupId` = 所选模式其后第一个含变形工段的生产模式，自动推导）；1 批×1 模式×同一天 1 条（唯一索引 `UK_BatchWeighing_Batch_Group_Date`，跨天可再称，下游取最近一次；同一天再次提交服务端删旧建新覆盖）；16 列扁平：称重日期/称重人/生产批号（MudLink→`/batches/{ProductionBatchId}`）/挂牌号/工单号/订单号/生产模式（WeighProcessName）/工厂牌号/规格（WeighProcessSpec）/支数/重量/理论单重（重量÷支数）/备注/附加照片/下生产模式（ProcessName）/下模式规格（ManufacturingSpec）；18 排序键（理论单重只排序不筛选）；服务端分页 + 模糊搜索（11 字段）+ 日期区间 + ExcelFilter + 列显隐 + 分页汇总（坯料支数/重量）+ 箭头导航；内联编辑 5 字段 + ConfirmDialog 删除；照片弹 `Shared/BatchWeighingPhotoDialog`（单条≤4 张）；列偏好 `col_prefs_batch-weighings_v5`、页面状态键 `batchweighings`；默认按称重日期降序；页级 `BatchView`、新建·编辑 `BatchEdit`、删除 `BatchFull`；创建页 `BatchWeighingCreate.razor`（列表式批量录入，A 记录填写 / B 填充数据只读，提交 `POST api/batch-weighing/batch`） |
| 90 | **EntrustedProcessings.razor** | /orders/entrusted-processing | 订单 | | 6 组列：①基本信息（加工单号 `FullOrderNo` SortKey=OrderNo / 委托客户 / 登记日期 / 状态）②来料（物料形态 / 标准牌号（必填下拉，工厂牌号只读推导）/ 工厂牌号 / 规格 / 制造状态 / 制态附录 / 单据来料支数 / 单据来料重量(kg) / 加工内容 / 备注）③交付要求（物料形态 / 交付规格 / 制造状态 / 制态附录 / 要求交付率(%) / 要求交付日期）④实物入出库（入原料库截止日 / 实收来料(支/重量kg) / 入成库截止日 / 加工品(支/重量kg) / 余次料(支/重量kg) / 待退货料(支/重量kg) / 实时入库率(%) / 出成库截止日 / 交付加工品(支/重量kg) / 余次料出库(支/重量kg) / 未加工退货(支/重量kg)）⑤计价（计价单位 / 单价 / 估算总价）⑥其他（审计列 创建人/创建时间/更新人/更新时间 默认隐藏）；服务端分页 + 模糊搜索 + 列显隐 + 分组标题栏；新建 `/orders/entrusted-processing/create`、编辑 `/orders/entrusted-processing/edit/{orderNo}`；列偏好 `entrusted_processing_v7`、页面状态键 `entrustedprocessing`；页级 `OrderView` / 写 `OrderEdit` |
| 91 | **EntrustedInventoryRaw.razor** | /entrusted-warehouse/raw | 受托加工库 | | 来料区台账；页仅路由与授权 `EntrustedWarehouseView`，主体复用 `Pages/Warehouse/EntrustedInventoryList.razor`（`Stage=Raw`）；页头按钮：入库历史 → 出库历史 → 来料进库（独立页 `/entrusted-warehouse/raw/inbound`）；库存列表只显示仍有结余的台账；「打印选中」+「出库筛选/退出筛选」开关（显露「原料出库(N)」→ 独立出库页 `/entrusted-warehouse/raw/outbound`，`EntrustedOutbound`，来料区不含生产批号，可选 对外料投产 / 未加工转库）；4 组列（基本信息 / 物料信息含标准牌号 / 数量重量 / 其他默认隐藏）；入库历史子路由 `/entrusted-warehouse/raw/inbound-history`（隐藏剩余支数/剩余重量，显示更正/删除）；出库历史子路由 `/entrusted-warehouse/raw/outbound-history`（`EntrustedOutboundHistory`）；列偏好 `entrusted_inventory_raw_v2`；写 `EntrustedWarehouseEdit`、删除 `EntrustedWarehouseDelete` |
| 92 | **EntrustedInventoryFinished.razor** | /entrusted-warehouse/finished | 受托加工库 | | 成品区台账（本厂加工成品入库 + 成品交付出库）；复用 `EntrustedInventoryList`（`Stage=Finished`）；页头按钮同来料区（入库历史 / 出库历史 / 成品入库，跳 `/entrusted-warehouse/finished/inbound`）；「出库筛选」开关 + 勾选批量交付出库 → 独立出库页 `/entrusted-warehouse/finished/outbound`（`EntrustedOutbound`，可选 交付加工品 / 余次料出库 / 未加工退货，可关联生产批号 `ProcessingBatchNo`）；首列勾选列（全选）+ 两态常显「打印选中」；入库历史子路由 `/entrusted-warehouse/finished/inbound-history`；出库历史子路由 `/entrusted-warehouse/finished/outbound-history`（`EntrustedOutboundHistory` 平面只读台账：列显隐 / 打印 / 勾选 / 排序 / ExcelFilter / 分页合计）；列偏好 `entrusted_inventory_finished_v2`；写 `EntrustedWarehouseEdit`、删除 `EntrustedWarehouseDelete` |
| 93 | **FinishedPackagings.razor** | /quality/finished-packaging | 质量 | | 成品包装列表（一条记录=一包）；新建页 `/quality/finished-packaging/create`；列偏好键 `finished-packaging`、`ColumnPrefsVersion=v9`；页级 `QualityView` / 写 `QualityEdit` |
| 94 | **NdtInspectionReports.razor** | /quality/ndt-reports | 质量 | | 无损检验报告列表（涡流/超声波 14 项技术参数）；新建页 `/quality/ndt-reports/create`；列偏好键 `ndt-inspection-report`、`ColumnPrefsVersion=v3`；页级 `QualityView` / 写 `QualityEdit` |
| 95 | **SubcontractFinishedOrders.razor** | /materials/finished-orders | 物料 | | 委外制成品列表（含「委外制成品未完成」折叠按钮）；新建/编辑页 `/materials/finished-orders/create`、`/materials/finished-orders/{Id:int}`；列偏好 `subcontract_finished_orders_v4`、页面状态键 `subcontractfinishedorders`；页级 `MaterialView` / 写 `MaterialEdit` |
| 96 | **EntrustedRawInboundHistory.razor** | /entrusted-warehouse/raw/inbound-history | 受托加工库 | | 包装页，复用 `<EntrustedInventoryList Stage="Raw" HistoryMode="true" />`；页级 `EntrustedWarehouseView` |
| 97 | **EntrustedFinishedInboundHistory.razor** | /entrusted-warehouse/finished/inbound-history | 受托加工库 | | 包装页，复用 `<EntrustedInventoryList Stage="Finished" HistoryMode="true" />`；页级 `EntrustedWarehouseView` |
| 98 | **EntrustedRawOutboundHistory.razor** | /entrusted-warehouse/raw/outbound-history | 受托加工库 | | 包装页，复用 `<EntrustedOutboundHistory Stage="Raw" />`；页级 `EntrustedWarehouseView` |
| 99 | **EntrustedFinishedOutboundHistory.razor** | /entrusted-warehouse/finished/outbound-history | 受托加工库 | | 包装页，复用 `<EntrustedOutboundHistory Stage="Finished" />`；页级 `EntrustedWarehouseView` |

---

## 4. 代码分离状态

列表页采用 `*.razor.cs` code-behind 分离模式（`*.razor.cs` 随 `.razor` 一并提交）。

---

## 5. 关键文件路径

| 类别 | 路径 |
|------|------|
| 页面文件 | `MES.Blazor/Pages/{Subdir}/*.razor`（按模块划分子目录） |
| Code-behind | `MES.Blazor/Pages/{Subdir}/*.razor.cs` |
| 前端 Service | `MES.Blazor/Services/{Context}/*Service.cs`（按上下文分子目录，共 12 个） |
| 后端 Service | `MES.Services/{Context}/*Service.cs`（+ 跨上下文 `Helpers/`、`Printing/`、`DataExchange/`、`DataFix/`、`Infrastructure/`、`Extensions/`） |
| API 控制器 | `MES.Api/Controllers/{Context}/*Controller.cs` |
| DTO | `MES.Core/DTOs/{Context}/*Dto.cs` / `*QueryParams.cs`（按上下文分子目录，共 13 个，含 `Shared/`） |
| 实体 | `MES.Data/Entities/{Context}/*.cs`（基类 `BaseEntity.cs` / `IAuditableEntity.cs` 在根） |
| 接口 | `MES.Core/Interfaces/{Context}/I*Service.cs` |
| 筛选扩展 | `MES.Services/Helpers/QueryableExtensions.cs` |
| 枚举映射 | `MES.Blazor/Helpers/DisplayHelper.cs` |
| ExcelFilter | `MES.Blazor/Components/ExcelFilter.razor` |
| 开发规范 | `docs/04_开发规范.md` |
| 菜单树（单一数据源） | `MES.Blazor/Shared/AppMenu.cs` + `AppMenuNode.cs`（桌面/手机共用 `AppMenu.Root`；**改动菜单只许改这里**，回归断言 `MES.Tests/Components/AppMenuTests.cs`） |
| 布局外壳 / 菜单渲染 | `ResponsiveLayout.razor`→ `MainLayout.razor`（桌面）/ `MobileLayout.razor`（手机）；菜单渲染 `DesktopMenuNode.razor` / `MobileMenuNode.razor` |
| 全站手机壳 | `MobileLayout.razor` 内真实渲染的 `<div class="mh-shell">`。⚠️ 用真实 div 做钩子，**禁止改成祖先容器 + 后代选择器**。⚠️ **手机竖屏宽表正常横滚的前提是各列表页 `<MudTable>` 显式加 `Breakpoint="Breakpoint.None"`**（MudBlazor 6.19 默认 `Breakpoint.Xs`，窄于 600px 会隐藏表头并把每条记录拆成「列名—值」竖排） |

---

## 6. 「生产批号 → 生产批次详情」链接台账

> 核查范围：全部列表页中显示「生产编号 / 生产批号 / 批次号」类列者。
> 目的：统一「点生产编号 → 看生产批次」的入口口径，避免各页行为漂移；遗漏项在此登记后续补。

### 6.1 链接方式选型原则

| 选型 | 判定条件 | 理由 |
|------|---------|------|
| **直接链接详情页** | 列表**行主体 = 批次**（一行一批次），「生产批号」是该行的主定位字段 | 用户点击意图就是"看这个批次的全部"；无跳转丢状态问题 |
| **弹窗（批次执行进度）** | 列表**行主体 ≠ 批次**（一行 = 计划/排程/待办），「生产批号」只是行内一个属性 | 用户只想"瞟一眼这批到哪了"，切页会丢失当前筛选/页签/分页状态 |
| **不链接** | 列语义是**仓库批次 / 库存批次**（`InventoryBatchDto.BatchNo`、`InventoryBatchNo`），与生产批次是不同实体 | 语义不同，链接过去是错误跳转 |
| **不链接（有意）** | 该列已是别的业务动作入口 | 见 6.4 |

### 6.2 已具备链接（现状基线）

**直接链接 `/batches/{id}`**

| 页面 | 路由 | 权限策略 | 备注 |
|------|------|---------|------|
| 生产批次 | `/batches` | BatchView | 详情列 `ViewDetail` |
| 生产记录 | `/production-records` | BatchView | |
| 工艺卡打印 | `/process-card-print` | BatchView | |
| 工段委外 | `/section-outsources` | BatchView | |
| 检验记录（过程检验 / 成品检验由「检验项目」派生，无独立形态开关） | `/quality/inspection-records` | QualityView | ；QualityView ⊄ BatchView → **按角色降级** |
| 不合格报告 | `/quality/ncr` | 仅登录（无页级策略） | 主表生产批号走「批次执行进度」弹窗（`ProgressLink`）；**按角色降级** |
| 报表总览·NCR 待处理 | `/reports/overview` | ReportView | 生产批号走「批次执行进度」弹窗（`ProgressLink`）；ReportView ⊆ BatchView 无需降级 |

**弹窗「批次执行进度」（3 处）**

| 页面 | 路由 | 权限策略 | 备注 |
|------|------|---------|------|
| 生产执行计划 | `/batch-plans` | SchedulingView | 走 `Shared/BatchProgressDialog.razor`；SchedulingView ⊄ BatchView → 按角色降级 |
| NCR 建单/编辑页 | `/quality/ncr/create`、`/quality/ncr/{Id:int}` | QualityView | ；「生产批号」为输入控件，**在字段右侧另加 `Timeline` 图标按钮**作为入口（非点击字段本身）；QualityView ⊄ BatchView → **按角色降级**；批次主键来自 `NcrLookupResultDto.ProductionBatchId` |
| 不合格报告待处理批次（`/quality/ncr` 两表 + NCR 建/编辑页卡片） | `/quality/ncr`、`/quality/ncr/create` | 仅登录 / QualityView | **「生产批号」改为 `ProgressLink`（批次执行进度弹窗）**、**「工单号」为 `ProgressLink`（工单进度树）**，`SalesOrderNo` 由 `NcrPendingCheckDto.SalesOrderNo` 回填；建单/回填动作改由**操作列 `AddCircle` 按钮**承担（`/quality/ncr` 两表 → `CreateFromPending`；建/编辑页卡片 → `FillFromCard`） |
| NCR 建单/编辑页表单「工单号」 | `/quality/ncr/create`、`/quality/ncr/{Id:int}` | QualityView | **文字可点链接**（`ProgressLink` 渲染在 `MudField` 内，无角色门禁；`api/order/progress` 仅需登录）；`SalesOrderNo` 来自 `NcrLookupResultDto.SalesOrderNo` / `NcrDto.SalesOrderNo` |
| 订单进度树（`Shared/OrderProgressTree.razor`） | `/orders/progress` + 首页「订单进度查询」卡 | **仅登录（无页级策略）** | ；叶子「生产批次名单」展开后批号可点（在产 / 在途分段，检验叶单段）；**无需权限降级**——`api/batch/{id}/tracking` 为 `[Authorize]` 仅需登录（首页放开），点批号不会 403 |

> ⚠️ **权限降级实现要点**：`Roles.Policies.BatchView` 是**逗号分隔多角色串**，`ClaimsPrincipal.IsInRole` 只认单角色名 → 必须 `Policies.BatchView.Split(',', RemoveEmptyEntries|TrimEntries).Any(user.IsInRole)`，否则恒 false、链接对所有人失效。

### 6.3 缺口台账

**A 组 · DTO 已含 `ProductionBatchId`，纯前端即可补（无后端/DB 改动）**

当前无未补页面。

| 页面 | 路由 | 列标签 | 列 Key | 未补原因 |
|------|------|--------|--------|---------|

**B 组 · DTO 无批次 Id，需后端补字段（照 NCR 模式：查询后按 BatchNo 反查 `ProductionBatch` 回填）**

| 页面 | 路由 | 列标签 | 备注 |
|------|------|--------|------|
| 委外回收 | `/outsource-recoveries` | 生产批号 | `OutsourceRecoveryDto` 无批次 Id，可经 `SectionOutsourceId` → `SectionOutsource.ProductionBatchId` 派生 |
| 用料计划 · 料况查询「可用库存查询」 | `/workorders/{WorkOrderId:int}/material-plan` → 跳转 `/workorders/{WorkOrderId:int}/inventory-plan/create` | 入库号 | 取数 `GET api/material-plan/inventory/available/{workOrderId}`（`AvailableInventoryBatchDto`）； |
| 用料计划 · 料况查询「库料改制查询」 | `/workorders/{WorkOrderId:int}/material-plan` → 跳转 `/workorders/{WorkOrderId:int}/rework-plan/create` | 入库号 | 同上； |
| 入库历史 | `/warehouse/inbound-history` | 生产批号 | `InventoryBatchDto.ProductionBatchNo` 为 string，无 Id |
| 库存查询 | `/warehouse` | 生产批号 | 同上 |

**C 组 · 8 个试验页（列标签「生产批号」，字段名 `ProductionBatchNo`）**

扩口 `/quality/flaring-test`、压扁 `/quality/flattening-test`、晶粒度 `/quality/grain-size-test`、硬度 `/quality/hardness-test`、
晶间腐蚀 `/quality/intergranular-corrosion-test`、金相 `/quality/metallographic-test`、点腐蚀 `/quality/pitting-corrosion-test`、室温拉伸 `/quality/tensile-test`。

> 此类检验以「生产编号」为基准，不是炉号（`ChemicalAnalysis` 的 `FurnaceNo` 为**真炉号**）。
> 本组属"应链接但未链接"：DTO 无 `ProductionBatchId`，要加链接需后端按 `ProductionBatchNo` 值反查批次回填 Id（同 NCR 做法）。

**D 组 · 语义待定（先确认再动）**

| 项 | 说明 |
|---|---|
| 仓库批次 vs 生产批次 | 出库历史 `/warehouse/outbound-history`、待出库作业页的「批次号/仓库批次」为**仓库批次**语义，**不应**跳生产批次详情；入库历史/库存查询的「生产批号」则确属生产批次 |

### 6.4 有意不加链接

| 位置 | 原因 |
|------|------|
| （已移出：不合格报告「待处理批次」卡片） | 原「生产批号 = 建单入口」冲突已解：「生产批号」改走批次执行进度弹窗，建单动作移到行尾「操作」列 `AddCircle` 按钮 |
| 各类 `*Create.razor` 表单内的「生产批号」 | 是**输入控件**（`IsRequired = true`），非展示列；**点击字段本身不开链接**（NCR 建单页改在字段右侧另用图标按钮作入口，见图 6.2） |
| 出库历史「退货-原仓库批」、仓库出库作业页 | 仓库批次语义，见 6.3 D 组 |

### 6.5 「工单号 → 工单进度树」与新建入口分离（2026-12-19）

统一原则：卡片内「工单号」不再直接跳转新建页，改为 `ProgressLink`（`Kind=WorkOrder`，`SalesOrderNo` 回填）打开工单进度树；新建动作改由行尾「操作」列 `AddCircle` 按钮承担。

| 页面 | 卡片 | 工单号链接 | 「+」按钮动作 |
|------|------|-----------|--------------|
| 采购订单 `/purchase-orders` | 工单采购计划执行状态 | `ProgressLink`（`SalesOrderNo` 取自 `ProcurementStatusDto.SalesOrderNo`） | 跳 `/purchase-orders/create` |
| 采购订单新建 `/purchase-orders/create` | 工单采购计划执行状态 | 同上 | `AddRowFromProcurement(context)`（下方列表加行，不跳转） |
| 圆棒穿孔 `/subcontract-orders` | 工单圆棒穿孔计划执行状态 | 同上 | 跳 `/subcontract-orders/create` |
| 圆棒穿孔新建 `/subcontract-orders/create` | 工单圆棒穿孔计划执行状态 | 同上 | `AddFromProcurement(context)`（下方列表加行，不跳转） |
| 子项查询 `/subcontract-return-items` | 圆钢待穿孔实时数据 | `ProgressLink`（`SubcontractPiercingPendingDto.SalesOrderNo`） | 跳 `/subcontract-orders/create` |
| 工单详情 `/workorders/{Id:int}` | 页眉「返回」按钮 | — | 跳 `/workorders`（工单生成列表页；「工单生成」页也已带「返回」按钮） |

> 后端补充：`ProcurementStatusDto` 新增 `SalesOrderNo`（`PurchaseOrderService.GetProcurementStatusAsync` / `GetPiercingProcurementStatusAsync` 从工单带出）。

---

> 使用方式：询问关于页面结构、上下文归属、列表页检查范围等问题时，可引用此文档作为参考基础。
