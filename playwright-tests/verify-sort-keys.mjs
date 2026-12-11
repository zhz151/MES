/**
 * 静态分析：验证前端 SortKey 在后端有对应的排序处理
 *
 * 检查内容：
 *   1. 提取所有 .razor.cs 中的 ColumnDef SortKey
 *   2. 映射到后端 Controller/Service
 *   3. 使用 ApplySort（反射通用）的服务 → 自动通过
 *   4. Hand-rolled switch 的服务 → 从代码读取分支并交叉验证
 *
 * 使用: node playwright-tests/verify-sort-keys.mjs
 */
import fs from 'fs';
import path from 'path';
import { fileURLToPath } from 'url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const PROJECT_DIR = path.resolve(__dirname, '..');

// ============================================================
// 1. Hand-rolled switch 服务的精确分支（从代码验证）
// ============================================================
// 每个分支列表是在小写比较下的值（除非标记为 caseSensitive）
const HAND_ROLLED_SORT_SERVICES = {
  'OrderService.cs': {
    serviceFile: 'MES.Services/Order/OrderService.cs',
    caseSensitive: false,
    switchBranches: [
      'ordernumber', 'signdate', 'status', 'salesman', 'customershortname',
      'deliverystart', 'deliveryend', 'hasdelaypenalty',
      'totalcontractweight', 'itemcount', 'lastchangedate', 'schedulestage',
      'urgencylevel', 'estimatedcompletiondate', 'finishedinboundweight',
      'finishedoutboundweight', 'finishedstockweight', 'businesscompleted',
      'hastechnicalrequirement'
    ]
  },
  'ProductionRecordService.cs': {
    serviceFile: 'MES.Services/Batch/ProductionRecordService.cs',
    caseSensitive: false,
    switchBranches: [
      'execdate', 'productionbatchno', 'workorderno', 'salesorderno',
      'processname', 'manufacturingspec', 'sectionname', 'sequencenumber',
      'equipmentname', 'operator', 'shift', 'quantity', 'weight', 'productstatus',
      'tagno', 'plantgrade', 'remark', 'uncutremainderremark', 'createdtime',
      'updatedtime', 'outtankstatus', 'completeddate', 'completedoperator',
      'completedshift', 'completedremark', 'datasource', 'completeddatasource',
      'outsourcevendor', 'sendoutdate', 'sendquantity', 'sendweight', 'status',
      'outsourcespec', 'expectedreturndate', 'isurgent'
    ]
  },
  'WorkOrderExecutionService.cs': {
    serviceFile: 'MES.Services/WorkOrder/WorkOrderExecutionService.cs',
    caseSensitive: false,
    switchBranches: [
      'workorderno', 'salesman', 'customershortname', 'signdate', 'deliverydate',
      'salesorderno', 'orderschedulestage', 'plantgrade', 'specification',
      'totalquantity', 'totalweight', 'inputquantity', 'inputweight',
      'inputoutputratio', 'inputstatus', 'lastrefreshtime', 'delaypenalty',
      'settlementmethod', 'materialname', 'deliverystate',
      'lengthstatus', 'minlength', 'maxlength', 'totalitemcount', 'totalmeters',
      'materialplanrate', 'materialplanstatus', 'materialplanexecutionstatus',
      'processcycle', 'materialplanproportion', 'theoreticalcutoffdate', 'cutoffarrivaldate',
      'reworktheoreticalproduceqty', 'reworktheoreticalproduceweight',
      'pendingreworkoutputqty', 'pendingreworkoutputweight', 'reworkstatus',
      'reworkinputconsistency', 'reworktheoreticaloutputqty', 'reworktheoreticaloutputweight',
      'processinspectiondefectqty', 'finalinspectiondefectqty',
      'convertedfinisheddefectqty', 'convertedfinisheddefectweight',
      'inputstartdate', 'inputenddate', 'totalbatchcount', 'theoreticaloutputqty',
      'prelossoutputqty', 'theoreticaloutputweight',
      'validbatchcount', 'validinputquantity', 'validinputweight', 'validoutputqty',
      'realtimeprelossoutputqty', 'validoutputweight', 'flowoutputratio',
      'flowtotalbatchcount', 'flowincompletebatchcount', 'flowmaxremainingworkdays',
      'flowstatus', 'warehousingstartdate', 'warehousingenddate',
      'warehousingtotalqty', 'warehousingtotalweight', 'wowarehousingstatus',
      'orderwarehousingstatus', 'effectiveinboundratio', 'criticalinboundratio',
      'criticalinboundstartdate', 'criticalinboundenddate', 'criticalinboundqty', 'criticalinboundweight',
      'criticalexempttransferratio', 'criticalexempttransferstartdate',
      'criticalexempttransferenddate', 'criticalexempttransferqty', 'criticalexempttransferweight',
      'orderinboundratio', 'orderinboundstartdate',
      'orderinboundenddate', 'orderinboundqty', 'orderinboundweight',
      'orderexempttransferratio', 'orderexempttransferstartdate',
      'orderexempttransferenddate', 'orderexempttransferqty', 'orderexempttransferweight',
      'schedulestage', 'totalremainingworkdays', 'urgencylevel', 'estimatedprocesscompletiondate',
      'daysdifffromdelivery', 'capacityworkdays', 'rawmateriallockremark',
      'roughtubeprocessing', 'inprocessrepair',
      'coldroll110', 'coldroll90', 'coldroll60', 'coldroll50', 'coldroll30',
      'coldroll20', 'ld50', 'threerollcoldroll', 'ld15', 'colddraw',
      'pipebending', 'pipecorrugating', 'pipefinning', 'additionalfinalinspection',
      'productionattentionprocess', 'currentprocess', 'nextprocess', 'isurging',
      'isbatchdelivery', 'ispaused', 'isforcecompleted',
      'adjustmentremark', 'productionflowproperty',
      'maxbatchremainingworkdays',
      'totalplanweight', 'totalavailableweight', 'totalmissingweight', 'unpurchasedweight',
      'actualinputweight', 'plantotalweight', 'planorderedweight', 'arrivedtotalweight',
      'orderedpendingweight', 'arrivedpendingoutweight', 'nonpickouttotalweight',
      'outselfunopenedtotalweight', 'outotherunopenedtotalweight',
      'outselfusedtotalweight', 'outotherusedtotalweight',
      'otherinventoryunopenedweight', 'otherinventoryusedweight', 'othersplitinputweight',
      'pendinginputtotalweight', 'totalbatchinputweight',
      'unplannedinputrate', 'divertedinputrate', 'estimatedinputratio', 'estimatedinputstatus',
      'planinputconsistency',
      'piercingplanweight', 'piercingsuboutweight', 'piercingpendingoutsourceweight',
      'piercingsubstatus', 'piercingsubinweight', 'piercingsubpendingweight',
      'piercingreturnstatus', 'piercingoutweight', 'piercingpendingoutweight',
      'piercingnonpickoutweight', 'piercingoutstatus',
      'piercingoutselfunopenedweight', 'piercingoutotherunopenedweight',
      'piercingoutselfusedweight', 'piercingoutotherusedweight',
      'semiplanweight', 'semiorderweight', 'semipendingpurchaseweight',
      'semiorderstatus', 'semiinweight', 'semipendingweight', 'semiinstatus',
      'semioutweight', 'semipendingoutweight', 'seminonpickoutweight', 'semioutstatus',
      'semioutselfunopenedweight', 'semioutotherunopenedweight',
      'semioutselfusedweight', 'semioutotherusedweight',
      'finishplanweight', 'finishorderweight', 'finishpendingpurchaseweight',
      'finishorderstatus', 'finishinweight', 'finishpendingweight', 'finishinstatus',
      'finishoutweight', 'finishpendingoutweight', 'finishnonpickoutweight', 'finishoutstatus',
      'finishoutselfunopenedweight', 'finishoutotherunopenedweight',
      'finishoutselfusedweight', 'finishoutotherusedweight',
      'inventoryoutunopenedweight', 'inventoryoutselfusedweight', 'splitinputweight',
      'subprodmaderatio', 'subprodstartdate', 'subprodrequirerecoverydate',
      'subprodrawnqty', 'subprodrawnweight', 'subprodtargetqty', 'subprodtargetweight',
      'subprodrecoverystatus', 'subprodrecoverydeadline',
      'subprodrecoveredqty', 'subprodrecoveredweight',
      'subinspmaderatio', 'subinspstartdate', 'subinsprequirerecoverydate',
      'subinsprawnqty', 'subinsprawnweight', 'subinsptargetqty', 'subinsptargetweight',
      'subinsprecoverystatus', 'subinsprecoverydeadline',
      'subinsprecoveredqty', 'subinsprecoveredweight',
      'standardgrade', 'deliverystateappendix', 'wallthicknesstype'
    ]
  },
  'InventoryService.cs': {
    serviceFile: 'MES.Services/Warehouse/InventoryService.cs',
    caseSensitive: false,
    switchBranches: [
      // 库存查询
      'salesorderno', 'orderitemids', 'standardgrade', 'sourceworkorderno',
      'inventorybatchno', 'materialform', 'qualitystatus', 'inbounddate',
      'remainingweight', 'remainingmeters', 'plantgrade', 'specification',
      'heatno', 'remainingquantity', 'initialquantity', 'initialweight',
      'unitweight', 'inboundsource', 'productionbatchno', 'sourceremark',
      'productiontype', 'packagingno', 'manufacturingstatus',
      'manufacturingstatusappendix', 'lengthstatus', 'workorderno', 'sourcename',
      'sourceorderno', 'minlength', 'maxlength', 'meters', 'actualspecification',
      'locationarea', 'locationrack', 'remark', 'sourceordersequence',
      'createdby', 'createdtime', 'updatedby', 'updatedtime'
    ]
  },
  'InventoryOutboundService.cs': {
    serviceFile: 'MES.Services/Warehouse/InventoryService.cs',
    caseSensitive: false,
    switchBranches: [
      // 出库查询
      'inventorybatchno', 'outbounddate', 'outboundtype', 'usagedestination',
      'workorderno', 'outboundquantity', 'outboundweight', 'targetcompany',
      'createdby', 'sourceorderno', 'returnsourceinventorybatchno', 'remark',
      'outboundmeters'
    ]
  },
  'CertificateService.cs': {
    serviceFile: 'MES.Services/Quality/CertificateService.cs',
    caseSensitive: false,
    switchBranches: [
      'certificateno', 'customername', 'issuedate',
      'productstandard', 'productname', 'deliverystatus'
    ]
  },
};

// ============================================================
// 2. 已知使用 ApplySort（反射通用）的页面 → 自动 PASS
// ============================================================
const APPLYSORT_PAGES = new Set([
  'Batches', 'SectionOutsources', 'OutsourceRecoveries',
  'ConfigParameters', 'Employees', 'Workstations', 'DailyOutputEstimates',
  'StandardWorkDays',
  'Equipments', 'InspectionRecords', 'MaintenanceOrders', 'RepairOrders',
  'Suppliers', 'PurchaseOrders', 'SubcontractOrders',
  'Customers',
  'ChemicalAnalyses', 'FlaringTests', 'FlatteningTests', 'FurnaceRegistrations',
  'GrainSizeTests', 'HardnessTests', 'IntergranularCorrosionTests', 'MetallographicTests',
  'Ncrs', 'PittingCorrosionTests', 'QualityInspectionRecords', 'TensileTests',
  'ChemicalCompositions', 'ChemicalValidationRules', 'GradeChemicalCompositions', 'GradeMappings',
  'GradePhysicalProperties', 'StandardInspectionRequirements', 'SubStandardQuickViews',
  'StandardRegisters',
  // ※ 2026-10-15：RawMaterialLockPlanAndExecution 页面已删除
  'BatchPlans', 'WorkOrderSchedules',
  'WarehouseInventory', 'PendingDelivery',
  'WorkOrders', 'OrderDemandAdjustment', 'MaterialPlanOverview',
]);

// ============================================================
// 3. Hand-rolled 排序的页面 → 需要交叉验证
// ============================================================
const HAND_ROLLED_SORT_PAGES = {
  'Orders': 'OrderService.cs',
  'ProductionRecords': 'ProductionRecordService.cs',
  'WorkOrderExecution': 'WorkOrderExecutionService.cs',
  'InboundHistory': 'InventoryService.cs',        // 入库/库存
  'OutboundHistory': 'InventoryOutboundService.cs', // 出库
  'Certificates': 'CertificateService.cs',
};

// ============================================================
// 4. 扫描 .razor.cs 中的 ColumnDef 定义
// ============================================================
function findAllColumnDefs(pageDir) {
  const files = fs.readdirSync(pageDir, { withFileTypes: true });
  let results = [];
  for (const file of files) {
    const fullPath = path.join(pageDir, file.name);
    if (file.isDirectory()) {
      results = results.concat(findAllColumnDefs(fullPath));
    } else if (file.name.endsWith('.razor.cs')) {
      const pageDefs = extractColumnDefsFromFile(fullPath);
      if (pageDefs) results.push(pageDefs);
    }
  }
  return results;
}

function extractColumnDefsFromFile(filePath) {
  const content = fs.readFileSync(filePath, 'utf-8');
  const colDefStart = content.indexOf('new() { Key = "');
  if (colDefStart === -1) return null;

  const columns = [];
  const colRegex = /new\(\)\s*\{([^}]+)\}/g;
  let match;
  while ((match = colRegex.exec(content)) !== null) {
    const block = match[1];
    const keyMatch = block.match(/Key\s*=\s*"([^"]+)"/);
    const labelMatch = block.match(/Label\s*=\s*"([^"]+)"/);
    const sortKeyMatch = block.match(/SortKey\s*=\s*"([^"]+)"/);
    if (keyMatch) {
      columns.push({
        key: keyMatch[1],
        label: labelMatch ? labelMatch[1] : keyMatch[1],
        sortKey: sortKeyMatch ? sortKeyMatch[1] : null,
      });
    }
  }
  if (columns.length === 0) return null;
  return {
    file: path.relative(PROJECT_DIR, filePath),
    pageName: path.basename(filePath, '.razor.cs'),
    columns,
  };
}

// ============================================================
// 5. 检查 Hand-rolled switch 是否覆盖 SortKey
// ============================================================
function checkSortCoverage(pageName, columns, serviceKey) {
  const serviceInfo = HAND_ROLLED_SORT_SERVICES[serviceKey];
  if (!serviceInfo) return [];

  const issues = [];

  for (const col of columns) {
    if (!col.sortKey) continue;

    const sortKeyLower = col.sortKey.toLowerCase();
    let found = false;

    if (serviceInfo.caseSensitive) {
      // 大小写敏感：精确匹配
      found = serviceInfo.switchBranches.includes(col.sortKey);
    } else {
      // 大小写不敏感：小写匹配
      found = serviceInfo.switchBranches.includes(sortKeyLower);
    }

    if (!found) {
      issues.push({
        page: pageName,
        column: col.key,
        label: col.label,
        sortKey: col.sortKey,
        service: serviceKey,
        severity: 'error',
        message: `SortKey="${col.sortKey}" 在 ${serviceKey} 的手工 switch 中找不到对应分支` +
          (serviceInfo.caseSensitive ? '（大小写敏感！）' : '')
      });
    }
  }
  return issues;
}

// ============================================================
// 6. 从 Service 文件读取实际 switch 分支（验证用）
// ============================================================
function readSwitchBranchesFromService(serviceRelPath) {
  const fullPath = path.join(PROJECT_DIR, serviceRelPath);
  if (!fs.existsSync(fullPath)) return null;

  const content = fs.readFileSync(fullPath, 'utf-8');
  const branches = [];
  // 匹配 switch 表达式中的 "xxx" => 模式
  const branchRegex = /["']([a-zA-Z]+)["']\s*=>/g;
  let m;
  while ((m = branchRegex.exec(content)) !== null) {
    branches.push(m[1]);
  }
  return branches.length > 0 ? [...new Set(branches)] : null;
}

// ============================================================
// 7. 主流程
// ============================================================
function main() {
  console.log('============================================');
  console.log('  SortKey vs 后端排序处理 交叉验证');
  console.log('============================================\n');

  const pagesDir = path.join(PROJECT_DIR, 'MES.Blazor', 'Pages');
  const pageDefs = findAllColumnDefs(pagesDir);
  console.log(`扫描了 ${pageDefs.length} 个页面文件\n`);

  const errors = [];
  const infoMessages = [];
  const autoPassPages = [];

  for (const page of pageDefs) {
    const pageName = page.pageName;

    if (HAND_ROLLED_SORT_PAGES[pageName]) {
      const serviceKey = HAND_ROLLED_SORT_PAGES[pageName];
      const colIssues = checkSortCoverage(pageName, page.columns, serviceKey);
      const serviceInfo = HAND_ROLLED_SORT_SERVICES[serviceKey];
      const sortKeyCount = page.columns.filter(c => c.sortKey).length;

      for (const issue of colIssues) {
        errors.push(issue);
      }

      const icon = colIssues.length > 0 ? '✗' : '✓';
      console.log(`  ${icon} ${pageName.padEnd(32)} Hand-rolled: ${serviceKey.replace('.cs', '')} (${serviceInfo.switchBranches.length} 分支, ${sortKeyCount} SortKeys)`);
      if (serviceInfo.caseSensitive) {
        console.log(`      ⚠ 大小写敏感 — 前端必须发送精确大小写的 SortKey`);
      }
    } else if (APPLYSORT_PAGES.has(pageName)) {
      autoPassPages.push(page);
      console.log(`  ✓ ${pageName.padEnd(32)} 通用 ApplySort（自动通过）`);
    } else {
      infoMessages.push({ page: pageName, msg: '未映射到后端服务' });
      console.log(`  ? ${pageName.padEnd(32)} 未映射`);
    }
  }

  // ============================================================
  // 输出结果
  // ============================================================
  console.log('\n--- 统计 ---');
  console.log(`ApplySort 通用服务: ${autoPassPages.length} 页`);
  console.log(`Hand-rolled switch: ${Object.keys(HAND_ROLLED_SORT_PAGES).length} 页`);
  console.log(`未映射: ${infoMessages.filter(m => m.msg === '未映射到后端服务').length} 页`);

  if (errors.length > 0) {
    console.log(`\n✗ 错误: ${errors.length}`);
    for (const e of errors) {
      console.log(`  [${e.page}] ${e.message}`);
      console.log(`    列: "${e.label}" (${e.column}), SortKey="${e.sortKey}"`);
    }
  }

  if (infoMessages.length > 0) {
    console.log(`\nℹ 提示: ${infoMessages.length}`);
    for (const i of infoMessages) {
      if (i.msg !== '未映射到后端服务') {
        console.log(`  [${i.page}] ${i.msg}`);
      }
    }
  }

  if (errors.length === 0) {
    console.log('\n✅ SortKey 验证通过 — 所有 SortKey 在后端有对应的排序处理');
  }

  // 详细信息（对比实际 vs 预期分支）
  console.log('\n--- Hand-rolled switch 分支验证 ---');
  for (const [serviceKey, info] of Object.entries(HAND_ROLLED_SORT_SERVICES)) {
    const actualBranches = readSwitchBranchesFromService(info.serviceFile);
    const expectedSet = new Set(info.switchBranches.map(b => b.toLowerCase()));

    console.log(`\n  ${serviceKey.replace('.cs', '')}:${info.caseSensitive ? ' [大小写敏感]' : ''}`);
    console.log(`    期望: ${info.switchBranches.length} 分支`);
    if (actualBranches) {
      const actualLower = new Set(actualBranches.map(b => b.toLowerCase()));
      const missingFromCode = info.switchBranches.filter(b => !actualLower.has(b.toLowerCase()));
      const extraInCode = actualBranches.filter(b => !expectedSet.has(b.toLowerCase()));
      console.log(`    实际: ${actualBranches.length} 分支（读取自代码）`);
      if (missingFromCode.length > 0) {
        console.log(`    ⚠ 脚本中的分支在代码中未找到: ${missingFromCode.join(', ')}`);
      }
      if (extraInCode.length > 0) {
        console.log(`    ℹ 代码中有但脚本未列出: ${extraInCode.join(', ')}`);
      }
    } else {
      console.log(`    实际: 未能解析分支`);
    }
  }
}

main();
