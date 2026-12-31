-- ============================================================
-- baseline-reset.sql - reset a MESSN clone to the reusable baseline (Scheme B)
--
-- Target DB: a TEMP database restored from a fresh MESSN backup
--            (e.g. MES_BASE_BUILD). NEVER run this on MESSN itself.
-- Preconditions : temp DB restored from MESSN backup (latest migrations applied)
-- Output        : baseline DB = MESSN schema + L1 industry base + cleared unit data
--                 + reset generic starting values
-- Policy source : MES.Services/DataExchange/DataClearPolicy.cs
--                 (IndustryBaseKeys 13 / UnitConfigKeys 19) + docs/15 checklist
--
-- What is DELETED (unit data):
--   * tier 1-4 per DataClearPolicy (staff / equipment+records / partner profiles /
--     business 51 tables), cascade child tables, QualityTestAttachment, Notification,
--     3 read models (OrderListSummary / WorkOrderListSummary / WorkOrderExecutionSummary)
--   * product standard 8 tables + Workstations
--   * scheduling capacity / cold-roll machine config / work calendar
--   * PrintTitleConfigs (falls back to code default titles)
--   * UnitAccessConfigs (no row = no restriction; new unit configures its own)
--   * auth users + tokens (Admin is re-created by DbInitializer on first API start)
--     + 6 stale roles (Salary* x3, EntrustedWarehouse* x3) -> 49 code roles remain
--   * Hangfire runtime tables (keep [HangFire].[Schema])
-- What is RESET (generic starting values):
--   * NumberingRuleConfigs -> NumberingRuleKeys.Defaults (17 rules)
--   * CertificatePrintSettings.CompanyName -> ''
--   * SystemProfiles.CompanyName -> '' (SystemTitle stays 'MES 制造系统')
--   * StandardWorkDays IsEnabled / DisplayOrder -> DbInitializer sectionSeeds order
-- What is KEPT (L1 industry base / agreed exceptions):
--   * __EFMigrationsHistory, AspNetRoles(49), Warehouses(8), EnumDisplayDefinitions,
--     DictValueDefinitions, ConfigParameters, ProcessDefinitions, SectionStandardDays,
--     StandardWorkDays (rows kept; Remark/SectionName untouched),
--     SectionParagraphConfigs (44 rows, all NULL targets), ProcessCycleDefaults (1/20),
--     DailyOutputEstimates (7 rows), NdtInspectionParamConfig(2),
--     AttachmentRetentionConfigs, CertificatePrintSettings (other keys),
--     CertificatePrintColumnDefinitions / ProcessCardColumnDefinitions /
--     ProcessCardStyleDefinitions / PrintTitleGlobalConfigs,
--     OperationLog, LoginLogs, [HangFire].[Schema]
--
-- Usage (from repo root, relative -o path to avoid MSYS mangling):
--   sqlcmd -S <server> -E -d MES_BASE_BUILD -f 65001 -b -i scripts/db/baseline-reset.sql -o out.txt
-- ============================================================
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
:on error exit
GO

-- 0) temporarily disable all FK / CHECK constraints
EXEC sp_MSforeachtable 'ALTER TABLE ? NOCHECK CONSTRAINT ALL';
GO

BEGIN TRANSACTION;

-- 1) tier 1-4 per DataClearPolicy
-- tier 1
DELETE FROM [Employees];
DELETE FROM [WorkshopAreas];
-- tier 2
DELETE FROM [Equipment];
DELETE FROM [RepairOrder];
DELETE FROM [RepairOrderAttachment];
DELETE FROM [MaintenanceOrder];
DELETE FROM [InspectionRecord];
-- tier 3
DELETE FROM [CustomerProfile];
DELETE FROM [SupplierProfile];
DELETE FROM [OutsourceVendorProfile];
-- tier 4 orders
DELETE FROM [SalesOrder];
DELETE FROM [OrderItem];
DELETE FROM [ProductRequirement];
DELETE FROM [EntrustedProcessingOrder];
-- tier 4 work orders
DELETE FROM [WorkOrder];
DELETE FROM [FixedLengthWorkOrder];
DELETE FROM [OrderDemandAdjustment];
DELETE FROM [PurchaseSemiPlan];
DELETE FROM [PurchaseFinishedPlan];
DELETE FROM [RoundBarPiercingPlan];
DELETE FROM [SemiPlanProcessGroup];
DELETE FROM [PiercingPlanProcessGroup];
-- tier 4 materials
DELETE FROM [PurchaseOrder];
DELETE FROM [SubcontractOrder];
DELETE FROM [SubcontractFinishedOrder];
DELETE FROM [SubcontractReturnItem];
-- tier 4 warehouse
DELETE FROM [InventoryBatch];
DELETE FROM [OutboundRecord];
-- tier 4 production
DELETE FROM [ProductionBatch];
DELETE FROM [ProcessGroup];
DELETE FROM [ProductionRecord];
DELETE FROM [ProductionRecordCutLine];
DELETE FROM [ProductionRecordAttachment];
DELETE FROM [SectionOutsource];
DELETE FROM [OutsourceRecovery];
DELETE FROM [BatchWeighing];
DELETE FROM [BatchWeighingAttachment];
DELETE FROM [ProductionBatchInventory];
-- tier 4 quality
DELETE FROM [QualityInspectionRecord];
DELETE FROM [QualityInspectionRecordAttachment];
DELETE FROM [FinishedPackagingRecord];
DELETE FROM [FinishedPackagingAttachment];
DELETE FROM [FinishedPackagingCutLine];
DELETE FROM [NdtInspectionReport];
DELETE FROM [HardnessTest];
DELETE FROM [GrainSizeTest];
DELETE FROM [PittingCorrosionTest];
DELETE FROM [IntergranularCorrosionTest];
DELETE FROM [TensileTest];
DELETE FROM [MetallographicTest];
DELETE FROM [FlatteningTest];
DELETE FROM [FlaringTest];
DELETE FROM [ChemicalAnalysis];
DELETE FROM [FurnaceRegistration];
DELETE FROM [Ncr];
DELETE FROM [NonconformingFeedback];
DELETE FROM [NonconformingFeedbackAttachment];
DELETE FROM [InspectionPatrol];
DELETE FROM [InspectionPatrolAttachment];
DELETE FROM [ColdRollDrawFirstInspection];
DELETE FROM [ColdRollDrawFirstInspectionAttachment];
DELETE FROM [Certificate];
DELETE FROM [CertificateItem];
-- tier 4 entrusted warehouse
DELETE FROM [EntrustedInventoryBatch];
DELETE FROM [EntrustedOutboundRecord];
-- tier 4 planning
DELETE FROM [WorkOrderPlan];
DELETE FROM [BatchPlanSchedules];
DELETE FROM [BatchColdRollPlans];
DELETE FROM [ColdRollSpecSchedule];
-- soft references: lab test attachments / notifications
DELETE FROM [QualityTestAttachment];
DELETE FROM [Notification];
-- read models
DELETE FROM [OrderListSummary];
DELETE FROM [WorkOrderListSummary];
DELETE FROM [WorkOrderExecutionSummary];

-- 2) product standards (8 tables) + workstations
DELETE FROM [StandardGradeMapping];
DELETE FROM [StandardRegister];
DELETE FROM [StandardRegisterItem];
DELETE FROM [GradeChemicalComposition];
DELETE FROM [GradePhysicalProperty];
DELETE FROM [SubStandardQuickView];
DELETE FROM [StandardInspectionRequirement];
DELETE FROM [FactoryInspectionRequirement];
DELETE FROM [Workstations];

-- 3) scheduling capacity / cold-roll machine config / work calendar /
--    print title overrides / unit access config
DELETE FROM [ColdRollCapacity];
DELETE FROM [ColdRollMachineConfig];
DELETE FROM [WorkCalendarDays];
DELETE FROM [PrintTitleConfigs];
DELETE FROM [UnitAccessConfigs];

-- 4) auth users/tokens (Admin re-created on first start) + stale roles
DELETE FROM [RefreshToken];
DELETE FROM [AspNetUserRoles];
DELETE FROM [AspNetUserClaims];
DELETE FROM [AspNetUserLogins];
DELETE FROM [AspNetUserTokens];
DELETE FROM [AspNetUsers];
DELETE FROM [AspNetRoles]
WHERE [Name] IN (N'SalaryViewer', N'SalaryEditor', N'SalaryFull',
                 N'EntrustedWarehouseViewer', N'EntrustedWarehouseEditor', N'EntrustedWarehouseFull');

-- 5) Hangfire runtime tables (keep [HangFire].[Schema])
DELETE FROM [HangFire].[JobParameter];
DELETE FROM [HangFire].[State];
DELETE FROM [HangFire].[Job];
DELETE FROM [HangFire].[Hash];
DELETE FROM [HangFire].[Set];
DELETE FROM [HangFire].[List];
DELETE FROM [HangFire].[Counter];
DELETE FROM [HangFire].[AggregatedCounter];
DELETE FROM [HangFire].[Server];
DELETE FROM [HangFire].[JobQueue];

-- 6) numbering rules -> NumberingRuleKeys.Defaults
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'A', [DateFormat]=N'yyMM', [PrefixDateSeparator]=N'', [SeqSeparator]=N'', [SeqDigits]=3 WHERE [RuleKey]=N'SalesOrder';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'CG', [DateFormat]=N'yyMMdd', [PrefixDateSeparator]=N'', [SeqSeparator]=N'', [SeqDigits]=3 WHERE [RuleKey]=N'PurchaseOrder';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'WW', [DateFormat]=N'yyMMdd', [PrefixDateSeparator]=N'', [SeqSeparator]=N'', [SeqDigits]=3 WHERE [RuleKey]=N'SubcontractOrder';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'WZ', [DateFormat]=N'yyMMdd', [PrefixDateSeparator]=N'', [SeqSeparator]=N'', [SeqDigits]=3 WHERE [RuleKey]=N'SubcontractFinished';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'JG', [DateFormat]=N'yyMMdd', [PrefixDateSeparator]=N'', [SeqSeparator]=N'', [SeqDigits]=2 WHERE [RuleKey]=N'EntrustedProcessing';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'DW', [DateFormat]=N'yyMMdd', [PrefixDateSeparator]=N'', [SeqSeparator]=N'', [SeqDigits]=3 WHERE [RuleKey]=N'EntrustedInventory';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'CK', [DateFormat]=N'yyMMdd', [PrefixDateSeparator]=N'', [SeqSeparator]=N'', [SeqDigits]=3 WHERE [RuleKey]=N'WarehouseInbound';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'EQ', [DateFormat]=N'', [PrefixDateSeparator]=N'', [SeqSeparator]=N'-', [SeqDigits]=3 WHERE [RuleKey]=N'Equipment';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'DJ', [DateFormat]=N'yyyyMMdd', [PrefixDateSeparator]=N'-', [SeqSeparator]=N'-', [SeqDigits]=3 WHERE [RuleKey]=N'EquipmentInspection';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'BY', [DateFormat]=N'yyyyMMdd', [PrefixDateSeparator]=N'-', [SeqSeparator]=N'-', [SeqDigits]=3 WHERE [RuleKey]=N'EquipmentMaintenance';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'WX', [DateFormat]=N'yyyyMMdd', [PrefixDateSeparator]=N'-', [SeqSeparator]=N'-', [SeqDigits]=3 WHERE [RuleKey]=N'EquipmentRepair';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'', [DateFormat]=N'yyMM', [PrefixDateSeparator]=N'', [SeqSeparator]=N'-', [SeqDigits]=4 WHERE [RuleKey]=N'BatchNo';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'ZBS', [DateFormat]=N'yyMM', [PrefixDateSeparator]=N'-', [SeqSeparator]=N'-', [SeqDigits]=2 WHERE [RuleKey]=N'Certificate';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'P', [DateFormat]=N'yyMMdd', [PrefixDateSeparator]=N'', [SeqSeparator]=N'-', [SeqDigits]=3 WHERE [RuleKey]=N'Packaging';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'KH', [DateFormat]=N'', [PrefixDateSeparator]=N'', [SeqSeparator]=N'', [SeqDigits]=4 WHERE [RuleKey]=N'Customer';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'SU', [DateFormat]=N'', [PrefixDateSeparator]=N'', [SeqSeparator]=N'', [SeqDigits]=4 WHERE [RuleKey]=N'Supplier';
UPDATE [NumberingRuleConfigs] SET [Prefix]=N'WV', [DateFormat]=N'', [PrefixDateSeparator]=N'', [SeqSeparator]=N'', [SeqDigits]=4 WHERE [RuleKey]=N'OutsourceVendor';

-- 7) certificate print setting: company name back to empty placeholder
UPDATE [CertificatePrintSettings] SET [Value]=N'' WHERE [Key]=N'CompanyName';

-- 8) system profile: company name back to empty placeholder
UPDATE [SystemProfiles] SET [CompanyName]=N'';

-- 9) standard work days: IsEnabled / DisplayOrder -> code default (DbInitializer sectionSeeds)
UPDATE [StandardWorkDays] SET [DisplayOrder]=1,  [IsEnabled]=1 WHERE [SectionKey]=N'ColdRolling';
UPDATE [StandardWorkDays] SET [DisplayOrder]=2,  [IsEnabled]=1 WHERE [SectionKey]=N'OilPipeCut';
UPDATE [StandardWorkDays] SET [DisplayOrder]=3,  [IsEnabled]=1 WHERE [SectionKey]=N'Degrease';
UPDATE [StandardWorkDays] SET [DisplayOrder]=4,  [IsEnabled]=1 WHERE [SectionKey]=N'EmulsionWash';
UPDATE [StandardWorkDays] SET [DisplayOrder]=5,  [IsEnabled]=1 WHERE [SectionKey]=N'UltrasonicWash';
UPDATE [StandardWorkDays] SET [DisplayOrder]=6,  [IsEnabled]=1 WHERE [SectionKey]=N'ClothPolish';
UPDATE [StandardWorkDays] SET [DisplayOrder]=7,  [IsEnabled]=0 WHERE [SectionKey]=N'Extra2';
UPDATE [StandardWorkDays] SET [DisplayOrder]=8,  [IsEnabled]=1 WHERE [SectionKey]=N'BrightAnnealing';
UPDATE [StandardWorkDays] SET [DisplayOrder]=9,  [IsEnabled]=1 WHERE [SectionKey]=N'Solution';
UPDATE [StandardWorkDays] SET [DisplayOrder]=10, [IsEnabled]=1 WHERE [SectionKey]=N'Straighten';
UPDATE [StandardWorkDays] SET [DisplayOrder]=11, [IsEnabled]=1 WHERE [SectionKey]=N'CutToLength';
UPDATE [StandardWorkDays] SET [DisplayOrder]=12, [IsEnabled]=1 WHERE [SectionKey]=N'ThicknessMeasure';
UPDATE [StandardWorkDays] SET [DisplayOrder]=13, [IsEnabled]=1 WHERE [SectionKey]=N'Pickle';
UPDATE [StandardWorkDays] SET [DisplayOrder]=14, [IsEnabled]=1 WHERE [SectionKey]=N'OuterPolish';
UPDATE [StandardWorkDays] SET [DisplayOrder]=15, [IsEnabled]=1 WHERE [SectionKey]=N'InnerPolish';
UPDATE [StandardWorkDays] SET [DisplayOrder]=16, [IsEnabled]=1 WHERE [SectionKey]=N'InnerGrinding';
UPDATE [StandardWorkDays] SET [DisplayOrder]=17, [IsEnabled]=1 WHERE [SectionKey]=N'OuterSpotGrinding';
UPDATE [StandardWorkDays] SET [DisplayOrder]=18, [IsEnabled]=1 WHERE [SectionKey]=N'SandBlasting';
UPDATE [StandardWorkDays] SET [DisplayOrder]=19, [IsEnabled]=1 WHERE [SectionKey]=N'ShotBlasting';
UPDATE [StandardWorkDays] SET [DisplayOrder]=20, [IsEnabled]=1 WHERE [SectionKey]=N'Inspection';
UPDATE [StandardWorkDays] SET [DisplayOrder]=21, [IsEnabled]=1 WHERE [SectionKey]=N'WeldingHead';
UPDATE [StandardWorkDays] SET [DisplayOrder]=22, [IsEnabled]=1 WHERE [SectionKey]=N'Welding';
UPDATE [StandardWorkDays] SET [DisplayOrder]=23, [IsEnabled]=1 WHERE [SectionKey]=N'Lubrication';
UPDATE [StandardWorkDays] SET [DisplayOrder]=24, [IsEnabled]=1 WHERE [SectionKey]=N'Packing';
UPDATE [StandardWorkDays] SET [DisplayOrder]=25, [IsEnabled]=1 WHERE [SectionKey]=N'Warehouse';
UPDATE [StandardWorkDays] SET [DisplayOrder]=26, [IsEnabled]=0 WHERE [SectionKey]=N'Extra1';
UPDATE [StandardWorkDays] SET [DisplayOrder]=27, [IsEnabled]=1 WHERE [SectionKey]=N'ColdDraw';
UPDATE [StandardWorkDays] SET [DisplayOrder]=28, [IsEnabled]=1 WHERE [SectionKey]=N'EndCutting';
UPDATE [StandardWorkDays] SET [DisplayOrder]=29, [IsEnabled]=1 WHERE [SectionKey]=N'InspectionSpare1';
UPDATE [StandardWorkDays] SET [DisplayOrder]=30, [IsEnabled]=1 WHERE [SectionKey]=N'InspectionSpare2';
UPDATE [StandardWorkDays] SET [DisplayOrder]=31, [IsEnabled]=1 WHERE [SectionKey]=N'Chamfering';
UPDATE [StandardWorkDays] SET [DisplayOrder]=32, [IsEnabled]=1 WHERE [SectionKey]=N'OtherDeformation';
UPDATE [StandardWorkDays] SET [DisplayOrder]=35, [IsEnabled]=1 WHERE [SectionKey]=N'PMIInspection';
UPDATE [StandardWorkDays] SET [DisplayOrder]=37, [IsEnabled]=1 WHERE [SectionKey]=N'Endoscopy';
UPDATE [StandardWorkDays] SET [DisplayOrder]=38, [IsEnabled]=1 WHERE [SectionKey]=N'HydrostaticPressure';
UPDATE [StandardWorkDays] SET [DisplayOrder]=39, [IsEnabled]=1 WHERE [SectionKey]=N'UnderwaterPneumatic';
UPDATE [StandardWorkDays] SET [DisplayOrder]=40, [IsEnabled]=1 WHERE [SectionKey]=N'EddyCurrent';
UPDATE [StandardWorkDays] SET [DisplayOrder]=41, [IsEnabled]=1 WHERE [SectionKey]=N'Ultrasonic';
UPDATE [StandardWorkDays] SET [DisplayOrder]=42, [IsEnabled]=1 WHERE [SectionKey]=N'PortColoring';

COMMIT TRANSACTION;
GO

-- 10) re-enable constraints WITH CHECK and verify
EXEC sp_MSforeachtable 'ALTER TABLE ? WITH CHECK CHECK CONSTRAINT ALL';
GO

DBCC CHECKCONSTRAINTS;
GO
