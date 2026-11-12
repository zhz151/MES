using System.Linq;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MES.Data.Migrations
{
    /// <summary>
    /// 生产计划薄表存量序号快照回填（纯数据迁移，无 DDL）。
    /// 背景：2026-10-18 起生产模式内工段号各自从 1 开始（迁移 PerProcessGroupSectionNumbering），
    /// 而 BatchPlanSchedules 里的 ExecutionSequence / TargetSequence 仍是「跨生产模式连续」的旧值，
    /// 与实时计算出的「全局工位号」不同尺度，会导致「原差/现差/执行反馈」判定错乱。
    /// 本迁移按与代码一致的规则重算这两列：
    ///   ExecutionSequence = 所属生产模式的全局起始偏移 + 当前工段组内序号
    ///   TargetSequence    = 按 FlowTarget 分支：成检=全批 9 个检验项全局最大位；
    ///                       完工冷轧=目标冷轧拔全局位+1；冷轧=目标冷轧拔全局位；
    ///                       荒管检/在制检=对应生产模式检验点全局位；成品检验=成检行首工段全局位-1。
    /// 采用临时表分步物化（CTE 直连在 1957×40 摊平 + 三处聚合下会超过默认 30s 命令超时）。
    /// </summary>
    public partial class BackfillBatchPlanScheduleGlobalSequences : Migration
    {
        /// <summary>生产模式上的 40 个工段/检验项序号列。</summary>
        private static readonly string[] SectionColumns =
        {
            "ColdRollDraw", "OilPipeCut", "Degrease", "EmulsionWash", "UltrasonicWash",
            "ClothPolish", "BrightAnnealing", "Solution", "Straighten", "Cut",
            "ThicknessMeasure", "Pickle", "OuterPolish", "InnerPolish", "InnerGrinding",
            "OuterSpotGrinding", "SandBlasting", "ShotBlasting", "Inspection", "WeldingHead",
            "Welding", "Lubrication", "Packing", "Warehouse", "Extra1", "Extra2",
            "ColdDraw", "Cut2", "Printing", "ColorMark", "Chamfering", "OtherDeformation",
            "PMIInspection", "Dimension", "Endoscopy", "HydrostaticPressure", "UnderwaterPneumatic",
            "EddyCurrent", "Ultrasonic", "PortColoring"
        };

        /// <summary>9 个检验项列。</summary>
        private static readonly string[] InspectionColumns =
        {
            "Inspection", "PMIInspection", "Dimension", "Endoscopy", "HydrostaticPressure",
            "UnderwaterPneumatic", "EddyCurrent", "Ultrasonic", "PortColoring"
        };

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 每个生产模式的非空工段数（用于累加全局起始偏移）
            var countExpr = string.Join(" + ",
                SectionColumns.Select(c => $"CASE WHEN p.[{c}] IS NULL THEN 0 ELSE 1 END"));

            var pgCreateCols = string.Join(",\r\n    ",
                SectionColumns.Select(c => $"[{c}] INT NULL"));
            var pgInsertCols = string.Join(", ", SectionColumns.Select(c => $"[{c}]"));
            var pgSelectCols = string.Join(", ", SectionColumns.Select(c => $"p.[{c}]"));

            // 40 个工段摊平为行：SectionKey / 组内序号 / 是否检验项 / 是否冷轧拔
            var sectionValues = string.Join(",\r\n        ",
                SectionColumns.Select(c =>
                    $"('{c}', o.[{c}], {(InspectionColumns.Contains(c) ? 1 : 0)}, {(c == "ColdRollDraw" ? 1 : 0)})"));

            // 当前工段名 → 所属生产模式列值
            var execCases = string.Join("\r\n                    ",
                SectionColumns.Select(c => $"WHEN '{c}' THEN o.[{c}]"));

            migrationBuilder.Sql($@"
IF OBJECT_ID('tempdb..#SectionPg') IS NOT NULL DROP TABLE #SectionPg;
CREATE TABLE #SectionPg (
    [Id] INT NOT NULL PRIMARY KEY,
    [ProductionBatchId] INT NOT NULL,
    [SequenceNumber] INT NOT NULL,
    [ProcessName] NVARCHAR(100) NULL,
    [N] INT NOT NULL,
    [Offs] INT NULL,
    {pgCreateCols}
);
INSERT INTO #SectionPg ([Id], [ProductionBatchId], [SequenceNumber], [ProcessName], [N], {pgInsertCols})
SELECT p.[Id], p.[ProductionBatchId], p.[SequenceNumber], p.[ProcessName], ({countExpr}), {pgSelectCols}
FROM [ProcessGroup] AS p;

WITH x AS (
    SELECT [Id],
           ISNULL(SUM([N]) OVER (
               PARTITION BY [ProductionBatchId]
               ORDER BY [SequenceNumber], [Id]
               ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS Offs
    FROM #SectionPg
)
UPDATE t
SET t.[Offs] = x.[Offs]
FROM #SectionPg AS t
INNER JOIN x ON x.[Id] = t.[Id];

IF OBJECT_ID('tempdb..#SectionPos') IS NOT NULL DROP TABLE #SectionPos;
CREATE TABLE #SectionPos (
    [ProductionBatchId] INT NOT NULL,
    [PgId] INT NOT NULL,
    [ProcessName] NVARCHAR(100) NULL,
    [SequenceNumber] INT NOT NULL,
    [SectionKey] VARCHAR(40) NOT NULL,
    [G] INT NOT NULL,
    [IsInspection] BIT NOT NULL,
    [IsColdRollDraw] BIT NOT NULL
);
INSERT INTO #SectionPos ([ProductionBatchId], [PgId], [ProcessName], [SequenceNumber], [SectionKey], [G], [IsInspection], [IsColdRollDraw])
SELECT o.[ProductionBatchId], o.[Id], o.[ProcessName], o.[SequenceNumber],
       s.[SectionKey], o.[Offs] + s.[LocalSeq], s.[IsInspection], s.[IsColdRollDraw]
FROM #SectionPg AS o
CROSS APPLY (VALUES
        {sectionValues}
) AS s([SectionKey], [LocalSeq], [IsInspection], [IsColdRollDraw])
WHERE s.[LocalSeq] IS NOT NULL;

CREATE INDEX IX_SectionPos_Batch ON #SectionPos ([ProductionBatchId], [ProcessName]);

IF OBJECT_ID('tempdb..#NewPlan') IS NOT NULL DROP TABLE #NewPlan;
;WITH PgAgg AS (
    SELECT [ProductionBatchId], [PgId], [ProcessName], [SequenceNumber],
           MIN([G]) AS FirstG,
           MAX(CASE WHEN [IsInspection] = 1 THEN [G] END) AS InspG
    FROM #SectionPos
    GROUP BY [ProductionBatchId], [PgId], [ProcessName], [SequenceNumber]
),
InsMax AS (
    SELECT [ProductionBatchId], MAX([G]) AS MaxG
    FROM #SectionPos
    WHERE [IsInspection] = 1
    GROUP BY [ProductionBatchId]
),
ColdRollG AS (
    SELECT [ProductionBatchId], [ProcessName], MAX([G]) AS G
    FROM #SectionPos
    WHERE [IsColdRollDraw] = 1
    GROUP BY [ProductionBatchId], [ProcessName]
),
FinalPg AS (
    SELECT [ProductionBatchId], FirstG FROM (
        SELECT [ProductionBatchId], FirstG,
               ROW_NUMBER() OVER (PARTITION BY [ProductionBatchId]
                                  ORDER BY [SequenceNumber] DESC, [PgId] DESC) AS rn
        FROM PgAgg
        WHERE [ProcessName] = 'AdditionalFinalInspection'
    ) t WHERE rn = 1
),
DeepInspPg AS (
    SELECT [ProductionBatchId], InspG FROM (
        SELECT [ProductionBatchId], InspG,
               ROW_NUMBER() OVER (PARTITION BY [ProductionBatchId]
                                  ORDER BY [SequenceNumber] DESC, [PgId] DESC) AS rn
        FROM PgAgg
        WHERE InspG IS NOT NULL
    ) t WHERE rn = 1
),
RoughTube AS (
    SELECT [ProductionBatchId], MAX(InspG) AS InspG
    FROM PgAgg WHERE [ProcessName] = 'RoughTubeProcessing'
    GROUP BY [ProductionBatchId]
),
InProcess AS (
    SELECT [ProductionBatchId], MAX(InspG) AS InspG
    FROM PgAgg WHERE [ProcessName] = 'InProcessRepair'
    GROUP BY [ProductionBatchId]
),
Att AS (
    SELECT bp.[BatchId],
        CASE bp.[FlowTarget]
            WHEN 'Inspection' THEN im.[MaxG]
            WHEN 'CompletionColdRoll' THEN cg.[G] + 1
            WHEN 'ColdRoll' THEN cg.[G]
            WHEN 'RoughTubeCheck' THEN rt.[InspG]
            WHEN 'InProcessCheck' THEN ip.[InspG]
            WHEN 'FinalCheck' THEN COALESCE(
                CASE WHEN fp.[FirstG] > 1 THEN fp.[FirstG] - 1 END,
                CASE WHEN dp.[InspG] > 1 THEN dp.[InspG] - 1 END)
            ELSE NULL
        END AS NewTarget
    FROM [BatchPlanSchedules] AS bp
    LEFT JOIN InsMax im ON im.[ProductionBatchId] = bp.[BatchId]
    LEFT JOIN ColdRollG cg ON cg.[ProductionBatchId] = bp.[BatchId] AND cg.[ProcessName] = bp.[FlowCRType]
    LEFT JOIN RoughTube rt ON rt.[ProductionBatchId] = bp.[BatchId]
    LEFT JOIN InProcess ip ON ip.[ProductionBatchId] = bp.[BatchId]
    LEFT JOIN FinalPg fp ON fp.[ProductionBatchId] = bp.[BatchId]
    LEFT JOIN DeepInspPg dp ON dp.[ProductionBatchId] = bp.[BatchId]
),
ExecCalc AS (
    SELECT [BatchId], [NewExec] FROM (
        SELECT bp.[BatchId],
               o.[Offs] + CASE b.[CurrentSectionName]
                    {execCases}
                    ELSE NULL END AS NewExec,
               ROW_NUMBER() OVER (PARTITION BY bp.[BatchId] ORDER BY o.[SequenceNumber], o.[Id]) AS rn
        FROM [BatchPlanSchedules] AS bp
        INNER JOIN [ProductionBatch] AS b ON b.[Id] = bp.[BatchId]
        INNER JOIN #SectionPg AS o ON o.[ProductionBatchId] = b.[Id] AND o.[ProcessName] = b.[CurrentGroupName]
    ) t WHERE rn = 1
)
SELECT bp.[BatchId],
       ex.[NewExec],
       CASE
           WHEN bp.[IsFlow] = 0 THEN 0
           WHEN bp.[TargetSequence] IS NULL THEN NULL
           ELSE att.[NewTarget]
       END AS NewTarget
INTO #NewPlan
FROM [BatchPlanSchedules] AS bp
LEFT JOIN ExecCalc ex ON ex.[BatchId] = bp.[BatchId]
LEFT JOIN Att att ON att.[BatchId] = bp.[BatchId];

UPDATE bp
SET bp.[ExecutionSequence] = np.[NewExec],
    bp.[TargetSequence] = np.[NewTarget]
FROM [BatchPlanSchedules] AS bp
INNER JOIN #NewPlan AS np ON np.[BatchId] = bp.[BatchId];

DROP TABLE #NewPlan;
DROP TABLE #SectionPos;
DROP TABLE #SectionPg;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 纯数据回填：旧「跨模式连续」口径已不可复原，故不做任何操作。
        }
    }
}
