# 正式上线数据切换 SOP（模拟数据 → 正式企业数据）

**版本：V1.0　最后更新：2026-12-25**

> 本文档是「把当前模拟数据切换成正式企业数据」的可执行清单。
> 依据：`MES.Data/AppDbContext.cs` 实际 DbSet 清单、`MES.Data/Seed/DbInitializer.cs` 种子逻辑、
> `MES.Services/DataExchange/DataExchangeRegistry.cs` 数据工具注册表、`docs/10_部署执行单.md` 建库路径。

---

## 0. 三条硬约束（先读，全部来自代码现况）

1. **不能「新建空库 + EF 迁移」重建结构**
   `InitialCompressed` 是空壳聚合迁移（Up/Down 均为空），后续 ~490 个增量迁移无法在空库上自建表，
   一跑就 4902「对象不存在」。→ 结构**只能**来自现有完整库：**整库备份 → 在原库上清数据**（或 RESTORE 副本再清）。
   见 `docs/10_部署执行单.md` 第 7 步「建库路径选择」。
2. **动手前必须整库备份**（`BACKUP ... WITH COMPRESSION`），清库 / 改配置不可逆。
3. **⚠️ `DbInitializer` 的 `!Any()` 种子会「回灌」**（重启 API 即触发）
   下面 11 张表在**表为空时**会被灌入**代码默认种子**：
   `Warehouses`（8 库）、`StandardWorkDays`（工段）、`SectionStandardDays`（工段天数）、
   `ProcessDefinitions`（生产模式）、`EnumDisplayDefinitions`（枚举）、`DictValueDefinitions`（字典）、
   `ConfigParameters`（全局参数）、`ProcessCycleDefaults`（默认天数）、`NumberingRuleConfigs`（编号规则）、
   `SectionParagraphConfigs`（产能均衡）、`DailyOutputEstimates`（规格日产预估）。
   → **要么清空后靠默认种子起步再按企业改；要么先把企业数据准备好再一次性导入**（二者选一，别中途重启裸奔）。
   另：角色（49 个）与 `Admin` 账号**每次启动幂等补建**（`RoleExists` / 按用户名查）；`Seed:EnableTestData` 默认 **false**，
   演示客户 `CustomerProfiles` 不会自动种（正式环境保持 false，不要打开）。

---

## 1. 数据域分层总表

| 层 | 处理 | 内容摘要 |
|---|---|---|
| **A. 平台常量** | ✅ 保留不删 | 枚举显示名、附件保留期、仓库档案（8 库）、49 个角色定义、菜单（前端静态）、`__EFMigrationsHistory` |
| **B. 企业主数据/参数** | 🔄 清空重配 | 基础资料、生产参数、系统参数（企业级部分）、产品标准、设备台账、客户/供应商/委外单位档案、打印与工艺卡配置、编号规则 |
| **C. 用户与权限** | 🔄 清账号留角色 | AspNetUsers 及关联、RefreshTokens、LoginLogs、OperationLogs |
| **D. 业务记录** | 🗑️ 全清 | 订单→项次→技术要求→工单→批次→生产记录→质量记录→出入库→采购/委外→NCR/报告 |
| **E. 读模型派生表** | 🗑️ 全清（自动重算） | `OrderListSummary`、`WorkOrderListSummary`、`WorkOrderExecutionSummary`、`Notifications` |

### 对原方案的三处订正（2026-12-25 核对代码后）

- ❌ **「计件标准」已不存在**：`PieceRateProductionCategory` / `PieceRateFinalInspectionCategory` / 维度因子档整套已删，无需处理。
- ❌ **「工资结算」上下文已不存在**：`AttendanceRecord` / 月度工资 / 津贴 / 考勤等已删（Salary 角色三档已删，现 49 角色不含它）。
- ⚠️ **「系统参数不需要动」不成立**：其中只有「系统-枚举」「系统-附件保留期」是平台级可保留；
  「结构-生产模式 / 结构-工段 / 结构-冷轧机台组 / 系统-字典 / 系统-全局参数 / 排程-* 4 页 / 周期-*（生产参数 3 页）」
  都是**企业级参数，必须按实际企业重配**。
- ⚠️ **「产品标准不需要动」需确认**：产品标准（标准号 / 牌号对照 / 化学成分 / 物理性能 / 检验项要求等）绑定企业实际产品规格；
  与企业现状一致才可保留，否则必须重配。

### 原方案遗漏的域（已补入 §2）

客户档案、供应商档案、委外单位档案、编号规则、打印配置、工艺卡打印列配置、无损检验参数配置、
自增 ID 序列、服务端内存缓存、前端 localStorage、附件物理文件、审计日志、读模型表、角色重建。

---

## 2. 逐表清单（表名 = EF 实体表名，按 `AppDbContext` 实际顺序）

### 2.A 保留（A 层，不动）

| 表 | 说明 |
|---|---|
| `AspNetRoles` | 49 个角色（`Roles.GetAllRoles()`，每次启动幂等补） |
| `EnumDisplayDefinitions` | 系统-枚举（枚举中文显示名） |
| `AttachmentRetentionConfigs` | 系统-附件保留期（≤0 = 跳过该表） |
| `Warehouses` | 仓库档案 8 库（ROUNDBAR/RAW/SEMI/WIP/EXTERNAL_FG/FG/FG_STOCK/DEFECT，只可改显示名） |
| `__EFMigrationsHistory` | 迁移历史（**绝不能删**） |

### 2.B 企业主数据 / 参数（清空后按企业重配）

**基础资料**

| 表 | 页面/数据工具名 | 备注 |
|---|---|---|
| `Workstations` | 基础资料-工位管理 | 工位 `SectionName` 唯一必填 |
| `Employees` | 基础资料-员工管理 | 与账号联动（`POST api/employee/sync-accounts`） |
| `CustomerProfiles` | 订单-客户档案 | 必填 `CustomerShortName`；订单/单据快照仍用 `CustomerUnit` |
| `SupplierProfiles` | 物料-供应商档案 | 全称 `SupplierFullName` + 简称 `SupplierName`（均必填） |
| `OutsourceVendorProfiles` | 生产执行-委外单位档案 | `VendorName`（简称）+ `VendorFullName`（全称） |
| `Equipment` | 设备-设备台账 | 点检/保养/维修 3 张子表是业务记录 |

**系统参数（企业级部分）**

| 表 | 页面/数据工具名 |
|---|---|
| `ProcessDefinitions` | 系统参数-生产模式（含工段映射） |
| `StandardWorkDays` | 系统参数-工段（工段显示名 / 标准天数 / 分类 / 启用） |
| `DictValueDefinitions` | 系统参数-字典（岗位 / 特殊牌号 / 特殊状态 / 交态附录 等） |
| `ConfigParameters` | 系统参数-全局参数（18 类 65 行） |
| `ColdRollMachineConfigs` | 结构-冷轧机台数 / 冷轧机台组配置（冷轧企业才用） |

**生产参数**

| 表 | 页面/数据工具名 |
|---|---|
| `SectionStandardDays` | 周期-工段天数 |
| `ProcessCycleDefaults` | 周期-默认天数（4 字段） |
| `DailyOutputEstimates` | 周期-规格日产预估 |
| `WorkCalendarDays` | 生产参数-工作日历 |
| `SectionParagraphConfigs` | 生产参数-产能均衡（段落日产） |
| `ColdRollCapacities` | 排程-冷轧产能档案（冷轧企业才用） |

**产品标准**

| 表 | 数据工具名 |
|---|---|
| `StandardRegisters` | 产品标准-标准号 |
| `StandardRegisterItems` | 产品标准-标准号子项目 |
| `StandardGradeMappings` | 产品标准-工厂牌号（复合键：StandardGrade + StandardGradeCategory） |
| `GradeChemicalCompositions` | 产品标准-牌号化学成分 |
| `GradePhysicalProperties` | 产品标准-标准牌号物理性能 |
| `SubStandardQuickViews` | 产品标准-子标准速览 |
| `StandardInspectionRequirements` | 产品标准-标准号检验项要求 |
| `FactoryInspectionRequirements` | 产品标准-工厂检验项要求 |

**配置（打印 / 工艺卡 / 编号 / 无损参数）**

| 表 | 数据工具名 |
|---|---|
| `NumberingRuleConfigs` | 编号规则配置（每类单据一行，`RuleKey` 不可改） |
| `PrintTitleGlobalConfigs` | 系统参数-打印配置 |
| `PrintTitleConfigs` | 系统参数-打印标题 |
| `ProcessCardColumnDefinitions` | 系统参数-工艺卡打印列配置（含工段列 → 工段变了必须重排） |
| `ProcessCardStyleDefinitions` | 系统参数-工艺卡打印样式配置 |
| `CertificatePrintSettings` | 系统参数-质量证明书打印设置 |
| `CertificatePrintColumnDefinitions` | 系统参数-质量证明书打印列配置 |
| `NdtInspectionParamConfigs` | 质量-无损检验参数配置 |

### 2.C 用户与权限（清账号、留角色）

| 表 | 处理 | 备注 |
|---|---|---|
| `AspNetUsers`（AppUser） | 清（或仅删非 Admin） | 清空后启动 API 会按 `Seed:AdminPassword` 重建 Admin |
| `AspNetUserRoles` / `AspNetUserClaims` / `AspNetUserLogins` / `AspNetUserTokens` / `AspNetRoleClaims` | 清 | 随用户走（FK 级联） |
| `RefreshTokens` | 清 | 不删旧 token 还能换新 token |
| `LoginLogs` | 清 | 审计日志 |
| `OperationLogs` | 清 | 操作日志（所有业务模块接入） |
| `AspNetRoles` | **保留** | 49 角色，DbInitializer 幂等补建 |

### 2.D 业务记录（全清）

> 下列为 `AppDbContext` 中全部业务/排程/质量/物料/仓库/设备记录表。表名均为 DbSet / 表名。

**订单**：`SalesOrders`、`OrderItems`、`ProductRequirements`、`OrderDemandAdjustments`
**工单**：`WorkOrders`、`WorkOrderPlans`、`PurchaseSemiPlans`、`PurchaseFinishedPlans`、`RoundBarPiercingPlans`、
`SemiPlanProcessGroups`、`PiercingPlanProcessGroups`、`FixedLengthWorkOrders`
**物料**：`PurchaseOrders`、`SubcontractOrders`、`SubcontractReturnItems`、`SubcontractFinishedOrders`、
`EntrustedProcessingOrders`、`EntrustedInventoryBatches`、`EntrustedOutboundRecords`
**仓库**：`InventoryBatches`、`OutboundRecords`
**批次**：`ProductionBatches`、`ProcessGroups`、`ProductionBatchInventories`、`ProductionRecords`、
`ProductionRecordCutLines`、`ProductionRecordAttachments`、`SectionOutsources`、`BatchWeighings`、
`BatchWeighingAttachments`、`OutsourceRecoveries`
**质量**：`QualityInspectionRecords`、`QualityInspectionRecordAttachments`、`FurnaceRegistrations`、`ChemicalAnalyses`、
`HardnessTests`、`GrainSizeTests`、`PittingCorrosionTests`、`IntergranularCorrosionTests`、`TensileTests`、
`MetallographicTests`、`FlatteningTests`、`FlaringTests`、`NdtInspectionReports`、`Ncrs`、`NonconformingFeedbacks`、
`NonconformingFeedbackAttachments`、`ColdRollDrawFirstInspections`、`ColdRollDrawFirstInspectionAttachments`、
`FinishedPackagingRecords`、`FinishedPackagingCutLines`、`FinishedPackagingAttachments`、`InspectionPatrols`、
`InspectionPatrolAttachments`、`QualityTestAttachments`、`Certificates`、`CertificateItems`
**设备**：`RepairOrders`、`RepairOrderAttachments`、`MaintenanceOrders`、`InspectionRecords`
**排程**：`BatchPlanSchedules`、`BatchColdRollPlans`、`ColdRollSpecSchedules`
**通知**：`Notifications`

### 2.E 读模型派生表（清空，重算）

| 表 | 说明 |
|---|---|
| `OrderListSummaries` | 订单列表读模型 |
| `WorkOrderListSummaries` | 工单列表读模型 |
| `WorkOrderExecutionSummaries` | 工单执行读模型 |

> 清空后业务保存时自动增量刷新；或调用 `POST api/workorder-execution/refresh-all` 全量重刷（需 `WorkOrderEdit` 角色）。

---

## 3. 执行步骤

### 阶段 0　备份（必做）

```sql
BACKUP DATABASE [MESSN]
  TO DISK = N'<SQL 默认 Backup 目录>\MESSN_before_golive_20261225.bak'
  WITH COMPRESSION, INIT;
```

- SQL 服务账户写不了 `C:\` 根，用 SQL 默认备份目录；
- 备份文件放到安全位置，上线后至少保留 1 个月。

### 阶段 1　清业务记录（2.D + 2.E）

**做法（推荐，省得排 FK 顺序）**：临时禁用外键检查 → 清表 → 恢复。

```sql
-- ① 全库外键暂停校验（同一会话内执行）
EXEC sp_MSforeachtable 'ALTER TABLE ? NOCHECK CONSTRAINT ALL';

-- ② 清 2.D + 2.E 全部表（清单见 §2.D / §2.E）
DELETE FROM [OrderItems];
DELETE FROM [ProductRequirements];
-- ... 其余业务表逐一 DELETE ...

-- ③ 恢复外键并立即校验
EXEC sp_MSforeachtable 'ALTER TABLE ? WITH CHECK CHECK CONSTRAINT ALL';
DBCC CHECKCONSTRAINTS;   -- 应返回 0 行
```

> 若不想用 `sp_MSforeachtable`，也可按「附件/明细 → 批次子表 → 批次 → 质量 → 物料 → 仓库 → 工单子表 → 工单 → 订单子表 → 订单 → 设备 → 读模型」的顺序逐表 `DELETE`。

### 阶段 2　清企业主数据 / 参数（2.B）

同样方式清 §2.B 全部表（可连同阶段 1 一起清）。
**注意**：清完后如果马上重启 API，`DbInitializer` 会把 §0 第 3 条里 11 张表的默认种子重新灌回 —— 这正是后面「重配」的起点，但**不要把"重启后默认种子"误当企业数据**。

### 阶段 3　清用户与权限（2.C）

```sql
DELETE FROM [AspNetUserRoles];
DELETE FROM [AspNetUserClaims];
DELETE FROM [AspNetUserLogins];
DELETE FROM [AspNetUserTokens];
DELETE FROM [AspNetRoleClaims];
DELETE FROM [RefreshTokens];
DELETE FROM [LoginLogs];
DELETE FROM [OperationLogs];
DELETE FROM [AspNetUsers];       -- 若想保留 Admin 则改为 WHERE UserName <> 'Admin'
-- AspNetRoles 不动（49 个）
```

### 阶段 4　重启 API → 确认默认骨架

- 配好环境变量 `Seed:AdminPassword`（**不要用默认 `Admin@123`**）后再启动；
- 启动后 `DbInitializer` 会：补 49 角色 → 建 `Admin` → 灌 `!Any()` 默认种子（8 库 / 工段 / 生产模式 / 枚举 / 字典 / 全局参数 / 工段天数 / 默认天数 / 编号规则 / 产能均衡 / 规格日产预估）；
- 核对骨架已生成（见 §4 第 2 步）。`Seed:EnableTestData` 保持 **false**。

### 阶段 5　按企业实际重配（2.B）

**数据工具导入顺序（= ImportOrder，先父后子）**：

| 顺序 | 实体 |
|---|---|
| 1 | 基础资料（工位、员工）、产品标准（标准号/牌号对照/化学成分/物理性能/检验项要求）、客户/供应商/委外单位档案、设备台账、系统参数（生产模式/工段/字典/全局参数/枚举/附件保留期）、生产参数（工段天数/默认天数/规格日产预估/工作日历/产能均衡）、冷轧产能/机台数、打印与工艺卡配置、编号规则、无损检验参数配置 |
| 2 | 销售订单、设备维修/保养/点检、受托加工 |
| 3 | 订单项次 |
| 4 | 技术要求 |
| 5 | 工单 |
| 6 | 工单计划 |
| 7 | 生产批次、采购订单、委外订单、委外制成品单、委外子项 |
| 8 | 生产模式、生产记录、工段委外、委外回收、称重、定尺明细、检验记录、包装、无损报告、各理化试验、库存、出库、投料来源明细、操作/登录日志 |
| 9 | 荒管采购计划、成品采购计划、圆棒穿孔计划、荒管采购生产模式、圆棒穿孔生产模式、自检反馈、巡检、轧拉首检 |

> 数据工具「下载模板 → 填 → 上传 → 预览 → 导入」；**旧 Excel 模板可能因列头改名失效，一律重新下载模板**。
> 也可在页面逐条维护（少量数据时）。

**重配顺序建议**：生产模式 → 工段 → 字典 → 全局参数 → 工段天数 / 默认天数 → 规格日产预估 / 产能均衡 → 工作日历 / 编号规则 → 产品标准 → 设备/工位/员工 → 客户/供应商/委外单位 → 打印/工艺卡配置 → 无损参数。

### 阶段 6　建用户与员工↔账号联动

1. 用户管理新建账号（不启用自动建员工）；
2. 员工页 `POST api/employee/sync-accounts` 补齐账号 ↔ 员工绑定（默认密码 123456，仅 `ScanViewer`）；
3. 按岗位给角色（49 角色 = Admin + 16 菜单 × 3 档）。

### 阶段 7　清缓存 + 通知客户端

- 服务端 `IMemoryCache`：工段/工序显示名映射、枚举/字典 `OverrideMap`（重启 API 即清空并重载）；
- 前端 localStorage：列偏好（如 `orders_pending_delivery`、`batch_create_pg_v2` 等），**列结构可能已变** → 让用户清浏览器站点数据或换新账号；
- **角色/权限变更后所有用户必须重新登录**（旧 JWT 里是旧角色名，不重登会「菜单全灭」）；
- 附件物理文件：`Attachment:RootPath`（缺省「程序目录/attachments」）下清空旧文件（`DELETE` 只删库行，物理文件要另删）。

### 阶段 8　可选：重置自增 ID（非必须）

`DELETE` 不会重置自增；新数据会从原最大 ID 继续。**ID 断续不影响业务**。确实想从 1 开始：

```sql
DBCC CHECKIDENT('SalesOrders', RESEED, 0);
-- 每张已清空的表各执行一次
```

---

## 4. 验收检查单

| # | 检查项 | 判据 |
|---|---|---|
| 1 | 角色数 | `SELECT COUNT(*) FROM AspNetRoles` = **49** |
| 2 | 默认骨架 | 仓库 8 行；工段 / 生产模式 / 枚举 / 字典 / 全局参数 / 编号规则 / 工段天数 / 默认天数 / 产能均衡 / 规格日产预估 非空 |
| 3 | 业务表清零 | §2.D + §2.E 各表 `COUNT(*) = 0` |
| 4 | 无约束违反 | `DBCC CHECKCONSTRAINTS` 返回 0 行 |
| 5 | 管理员登录 | Admin 可用（密码 = `Seed:AdminPassword`）；所有菜单可见（Admin 全权） |
| 6 | 权限 | 普通用户登录只看到所属菜单（角色模型：16 菜单 × 3 档） |
| 7 | 主线贯通 | 订单 → 项次 → 技术要求 → 工单 → 批次 → 生产记录 / 检验记录 能串起来 |
| 8 | 读模型 | `OrderListSummaries` / `WorkOrderListSummaries` / `WorkOrderExecutionSummaries` 有值且与源数据一致；可 `POST api/workorder-execution/refresh-all` 复核 |
| 9 | 数据工具 | 下载模板 → 原样导回 → 预览无红字 |
| 10 | 附件 | 新传一条附件能落盘、能读（`Attachment:RootPath` 可写） |
| 11 | 编号 | 新建订单/工单/批次/质保书编号符合 `NumberingRuleConfigs` |

---

## 5. 风险与陷阱（逐条自查）

1. **`DbInitializer` 回灌**：清空 11 张 `!Any()` 表后**一旦重启 API 就被灌默认种子**；别在"清完还没重配"时反复重启。
2. **`Seed:EnableTestData`**：正式环境必须 **false**；否则 `CustomerProfiles` 会灌 10 条演示客户。
3. **`Seed:AdminPassword`**：必须通过环境变量/配置注入强密码，默认 `Admin@123` 仅供开发。
4. **旧 JWT**：角色/账号改过后所有客户端要重新登录，否则菜单权限错乱（历史高频故障）。
5. **前端 localStorage 列偏好**：列结构若变，继续沿用旧偏好会列错位，建议清站点数据。
6. **附件物理文件**：只清库表不删磁盘文件 → 孤儿文件；反之亦然。`Attachment:RootPath` 缺省为程序目录 `attachments`。
7. **数据工具表头改名**：模板列头会变（如「供应商」/「客户简称」/「生产批号」/「工段/检验项」等），**旧模板必须重新下载**，否则「表头改名静默失效」。
8. **工艺卡列配置**：工段变了必须重排 `ProcessCardColumnDefinitions` 的工段列，否则工艺卡打印错位。
9. **`sqlcmd` 执行 DML 前**：`SET QUOTED_IDENTIFIER ON; GO`（表带筛选索引/计算列时 sqlcmd 默认 OFF 会报错）。
10. **自增 ID 不重置**：不 reset 不影响业务；要 reset 才 `DBCC CHECKIDENT`。
11. **备份验证**：`RESTORE VERIFYONLY FROM DISK=...` 验过再动手。
12. **回滚**：上线出问题 = 用阶段 0 的 `.bak` 还原（清空/改配置都可逆）。

---

## 附录 A　数据工具导入依赖（`ImportOrder` 关键）

- 客户档案先于销售订单；销售订单先于订单项次；订单项次先于技术要求 → 工单 → 工单计划 → 生产批次 → 生产记录/质量记录；
- 供应商/委外单位先于采购/委外订单；
- 工位、员工、设备、产品标准、字典/枚举/生产模式/工段 是基础，先导；
- 全部以 `DataExchangeRegistry` 注册的 `ImportOrder` 为准（有疑问直接在数据工具页面按分组顺序导）。

## 附录 B　对照：本次核对与旧说法（2026-12-25）

| 旧说法 | 现状（代码核实） |
|---|---|
| 有「计件标准」上下文 | ❌ 已删（无 `PieceRate*` 实体/文件） |
| 有「工资结算」上下文 | ❌ 已删（无 `AttendanceRecord` / 月度工资 / 津贴） |
| 「系统参数」可整块不动 | ⚠️ 仅枚举、附件保留期可留；生产模式/工段/字典/全局参数/排程/周期参数须重配 |
| 「产品标准」一定不动 | ⚠️ 视企业产品是否一致，不一致须重配 |
| 可新建空库跑迁移 | ❌ 不可（`InitialCompressed` 空壳，见部署执行单第 7 步） |
