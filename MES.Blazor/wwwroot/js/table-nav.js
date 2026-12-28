// 表格箭头导航：上下左右键在数据行单元格之间移动焦点
// 使用 capture 阶段捕获，避免被 MudBlazor 组件拦截事件冒泡
window.enableTableArrowNav = function (containerSelector) {
    const container = document.querySelector(containerSelector);
    if (!container) {
        console.debug('[ArrowNav] Container not found (retrying in 500ms):', containerSelector);
        setTimeout(function () {
            const retryContainer = document.querySelector(containerSelector);
            if (retryContainer && retryContainer.dataset.arrowNavEnabled !== 'true') {
                console.log('[ArrowNav] Retry setting up on:', containerSelector);
                window.enableTableArrowNav(containerSelector);
            }
        }, 500);
        return false;
    }

    if (container.dataset.arrowNavEnabled === 'true') return true;

    // 状态机：_mudSelectActive = true 表示 MudSelect 处于"下拉选择模式"
    // Enter 切换开关，Escape 退出，左右键离开时也会退出
    var _mudSelectActive = false;

    // 鼠标点击 MudSelect（输入框）时进入下拉模式
    // 鼠标点击选项（弹窗内）时退出下拉模式
    document.addEventListener('mousedown', function (e) {
        if (e.target.closest('.mud-popover')) {
            _mudSelectActive = false;
        } else if (e.target.closest('.mud-select')) {
            _mudSelectActive = true;
        }
    });

    // === MudSelect 弹出菜单选项导航辅助函数 ===
    // MudSelect 的弹出层由 MudBlazor 渲染在 document 根级（portal），
    // 不在表格容器内，因此从 document 级别查找
    function getPopoverItems() {
        var popover = document.querySelector('.mud-popover-open .mud-list');
        if (!popover) return null;
        var items = popover.querySelectorAll('.mud-list-item-clickable');
        return items.length > 0 ? Array.from(items) : null;
    }

    function getHighlightedIndex(items) {
        for (var i = 0; i < items.length; i++) {
            if (items[i].classList.contains('mud-selected-item')) return i;
        }
        return -1;
    }

    function highlightItem(items, index) {
        for (var i = 0; i < items.length; i++) {
            items[i].classList.remove('mud-selected-item');
        }
        if (index >= 0 && index < items.length) {
            items[index].classList.add('mud-selected-item');
            items[index].scrollIntoView({ block: 'nearest' });
        }
    }

    var handler = function (e) {
        var active = document.activeElement;
        if (!active || !active.closest('td')) return;

        var key = e.key;
        var activeMudSelect = active.closest('.mud-select');

        // === Enter 处理 ===
        if (key === 'Enter') {
            // MudCheckBox / MudSwitch 切换
            var activeCheckbox = active.closest('.mud-checkbox, .mud-switch');
            if (activeCheckbox && !activeMudSelect) {
                var nativeInput = activeCheckbox.querySelector('input[type="checkbox"]');
                if (nativeInput) {
                    nativeInput.click();
                    e.preventDefault();
                    e.stopPropagation();
                    return;
                }
            }
            // === MudSelect：已在下拉模式 → 点击当前高亮项确认选择 ===
            // JS 侧记录的高亮索引可能与 Blazor 不同（因为我们在 JS 侧导航），
            // 因此需要点击对应的 DOM 元素来触发 Blazor 的 MudSelectItem.OnClick 处理
            if (activeMudSelect && _mudSelectActive) {
                e.preventDefault();
                e.stopPropagation();
                var confirmItems = getPopoverItems();
                if (confirmItems) {
                    var hi = getHighlightedIndex(confirmItems);
                    if (hi >= 0 && confirmItems[hi]) {
                        confirmItems[hi].click(); // 触发 Blazor 选择逻辑
                    }
                }
                _mudSelectActive = false;
                return;
            }
            // === MudSelect：第一次 Enter → 打开下拉 ===
            if (activeMudSelect) {
                _mudSelectActive = true;
                return; // 不拦截，让 MudSelect 处理打开
            }
        }

        // === Escape 退出下拉模式 ===
        if (key === 'Escape' && activeMudSelect) {
            _mudSelectActive = false;
            return; // 不拦截，让 MudSelect 处理 Escape
        }

        // 只处理方向键
        if (!['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight'].includes(key)) return;

        // === 下拉模式：JS 侧直接操作 DOM 高亮 ===
        // 绕过 Blazor WASM 互调（JS→.NET→StateHasChanged→Render→DOM），
        // 直接在 JS 侧添加/移除 .mud-selected-item，实现即时响应
        if (_mudSelectActive && activeMudSelect && (key === 'ArrowUp' || key === 'ArrowDown')) {
            var popupItems = getPopoverItems();
            if (popupItems) {
                e.preventDefault();
                e.stopPropagation();
                var curIdx = getHighlightedIndex(popupItems);
                var newIdx = key === 'ArrowDown'
                    ? Math.min(curIdx + 1, popupItems.length - 1)
                    : Math.max(curIdx - 1, 0);
                if (newIdx !== curIdx || curIdx < 0) {
                    highlightItem(popupItems, newIdx);
                }
            }
            return;
        }

        // === 左右键离开 MudSelect 时退出下拉模式 ===
        if ((key === 'ArrowLeft' || key === 'ArrowRight') && activeMudSelect) {
            _mudSelectActive = false;
        }

        var currentTd = active.closest('td');
        var currentTr = currentTd.closest('tr');
        var tbody = currentTr.closest('tbody');
        if (!tbody) return;

        var rows = Array.from(tbody.querySelectorAll('tr'));
        var rowIndex = rows.indexOf(currentTr);
        var cells = Array.from(currentTr.querySelectorAll('td'));
        var cellIndex = cells.indexOf(currentTd);
        if (rowIndex < 0 || cellIndex < 0) return;

        var targetTd = null;
        var findInputCell = function (tds, start, step) {
            for (var i = start; i >= 0 && i < tds.length; i += step) {
                if (tds[i].querySelector('input, select, textarea, .mud-input'))
                    return tds[i];
            }
            return null;
        };

        switch (key) {
            case 'ArrowDown':
                if (rowIndex < rows.length - 1)
                    targetTd = rows[rowIndex + 1].querySelectorAll('td')[cellIndex];
                break;
            case 'ArrowUp':
                if (rowIndex > 0)
                    targetTd = rows[rowIndex - 1].querySelectorAll('td')[cellIndex];
                break;
            case 'ArrowRight':
                targetTd = findInputCell(cells, cellIndex + 1, 1);
                break;
            case 'ArrowLeft':
                targetTd = findInputCell(cells, cellIndex - 1, -1);
                break;
        }

        if (targetTd) {
            e.preventDefault();
            if (key === 'ArrowUp' || key === 'ArrowDown') e.stopPropagation();

            // 离开 MudSelect：blur 触发其关闭逻辑
            if (activeMudSelect) {
                var mudInput = activeMudSelect.querySelector('input:not([type=hidden])');
                if (mudInput && document.activeElement === mudInput) {
                    mudInput.blur();
                }
            }

            // 进入目标单元格
            var isTargetMudSelect = !!targetTd.querySelector('.mud-select');
            var targetInput = null;

            if (isTargetMudSelect) {
                targetInput = targetTd.querySelector('input:not([type=hidden])');
                if (targetInput) {
                    targetInput.focus();
                } else {
                    var mudDiv = targetTd.querySelector('.mud-input');
                    if (mudDiv) {
                        if (!mudDiv.getAttribute('tabindex')) {
                            mudDiv.setAttribute('tabindex', '-1');
                        }
                        mudDiv.focus();
                    }
                }
            } else {
                targetInput = targetTd.querySelector('select, input:not([type=hidden]), textarea');
                if (targetInput) {
                    targetInput.focus();
                    if (targetInput instanceof HTMLInputElement && targetInput.type !== 'checkbox' && targetInput.type !== 'number') {
                        targetInput.setSelectionRange(targetInput.value.length, targetInput.value.length);
                    }
                } else {
                    var mudInput = targetTd.querySelector('.mud-input');
                    if (mudInput) mudInput.click();
                    else {
                        var hiddenInput = targetTd.querySelector('input[type=hidden]');
                        if (hiddenInput) {
                            var mudSelect = hiddenInput.closest('.mud-select');
                            if (mudSelect) mudSelect.querySelector('.mud-input')?.click();
                        }
                    }
                }
            }
        } else if (key === 'ArrowUp' || key === 'ArrowDown') {
            // 没有目标单元格（已在首行/末行）：阻止事件传播到 MudSelect
            e.preventDefault();
            e.stopPropagation();
        }
    };

    container.addEventListener('keydown', handler, { capture: true });
    container.dataset.arrowNavEnabled = 'true';
    console.log('[ArrowNav] Setup complete on:', containerSelector);
    return true;
};

// 初始化分组标题栏：测量 MudTable 实际列宽并同步滚动
// 每次 OnAfterRenderAsync 均会调用，因此需防重复注册 scroll 监听
window.initGroupHeaders = function (tableSelector) {
    var wrapper = document.querySelector(tableSelector);
    if (!wrapper) return false;

    var headerScroll = wrapper.querySelector('.col-group-header-scroll');
    var headerBar = headerScroll ? headerScroll.querySelector('.col-group-header-bar') : null;
    if (!headerScroll || !headerBar) return false;

    var groupItems = headerBar.querySelectorAll('.col-group-header-item');
    if (groupItems.length === 0) return false;

    // 同步逻辑函数：测量 <th> 实际宽度并应用到分组标题栏
    function syncGroupWidths() {
        var tableContainer = wrapper.querySelector('.mud-table-container');
        if (!tableContainer) return;

        var thead = tableContainer.querySelector('thead');
        if (!thead) return;
        var headerRow = thead.querySelector('tr');
        if (!headerRow) return;
        var thCells = headerRow.querySelectorAll('th');
        if (thCells.length === 0) return;

        // 组标识优先取 th 上的 data-group-key（与页面 ColumnDef.GroupKey 一致，任何组都能区分）；
        // 未标注的旧页面回退到 CSS 类 col-gN。
        // ⚠️ 某组的 GroupKey 在 GetHeaderGroupCss 中没有对应类（如 GroupKey=5 → 空串）时，
        //    仅靠类名会把它与操作列（同样无类）合并成同一组，导致末组宽度吞并列宽、
        //    分组栏多出未更新宽度的占位项 → 整条分组栏被 flex 压缩而错位。
        function getGroupKey(th) {
            var attr = th.getAttribute ? th.getAttribute('data-group-key') : null;
            if (attr !== null && attr !== '') {
                var n = parseInt(attr, 10);
                return isNaN(n) ? 0 : n;
            }
            var match = (th.className || '').match(/\bcol-g(\d+)\b/);
            return match ? parseInt(match[1]) : 0;
        }

        var itemIndex = 0;
        var barTotalWidth = 0;
        var groupItemWidth = 0;
        var currentGk = null;
        var liveGroupItems = headerBar.querySelectorAll('.col-group-header-item');

        thCells.forEach(function (th) {
            var gk = getGroupKey(th);
            if (gk !== currentGk && currentGk !== null) {
                if (itemIndex < liveGroupItems.length) {
                    liveGroupItems[itemIndex].style.width = groupItemWidth + 'px';
                    barTotalWidth += groupItemWidth;
                    itemIndex++;
                }
                groupItemWidth = 0;
            }
            currentGk = gk;
            groupItemWidth += th.offsetWidth;
        });
        if (itemIndex < liveGroupItems.length) {
            liveGroupItems[itemIndex].style.width = groupItemWidth + 'px';
            barTotalWidth += groupItemWidth;
        }
        headerBar.style.width = barTotalWidth + 'px';
    }

    // 防重复注册 scroll + observer（仅首次调用注册一次）
    if (!wrapper.dataset.woeScrollInited) {
        wrapper.dataset.woeScrollInited = 'true';

        // 同步水平滚动：使用 transform 定位组标题栏
        // 不用 scrollLeft 的原因是：
        //   1. overflow:visible 时 scrollLeft 无效（非 scroll container）
        //   2. 竖向滚动条会使表格视口变窄，scrollLeft 同步后标题会偏移
        //  transform 直接根据表格 scrollLeft 平移组标题栏，无视视口宽度差
        var tableContainer = wrapper.querySelector('.mud-table-container');
        if (tableContainer) {
            tableContainer.addEventListener('scroll', function () {
                headerBar.style.transform = 'translateX(-' + tableContainer.scrollLeft + 'px)';
            });
        }

        // 初始同步（requestAnimationFrame 确保布局已就绪）
        requestAnimationFrame(syncGroupWidths);

        // ResizeObserver 监听 <th> + 容器宽度变化 → 自动同步分组标题栏
        // 监听容器可以捕获滚动条出现/消失导致的布局偏移
        var ro = new ResizeObserver(function () {
            requestAnimationFrame(syncGroupWidths);
        });
        if (tableContainer) {
            ro.observe(tableContainer);
        }
        var thead = wrapper.querySelector('.mud-table-container thead');
        if (thead) {
            var headerRow = thead.querySelector('tr');
            if (headerRow) {
                headerRow.querySelectorAll('th').forEach(function (th) { ro.observe(th); });
            }
            // MutationObserver 监听 thead 增删列（列显隐/排序变化）
            var mo = new MutationObserver(function () {
                // 新列出现时重新注册 ResizeObserver
                headerRow.querySelectorAll('th').forEach(function (th) { ro.observe(th); });
                requestAnimationFrame(syncGroupWidths);
            });
            mo.observe(thead, { childList: true, subtree: true, attributes: true, attributeFilter: ['style', 'class'] });
            wrapper._groupMo = mo;
        }
        wrapper._groupRo = ro;

        // ⚠️ ServerData 异步返回时 MudTable 只重渲染自己的 tbody，父组件的
        // OnAfterRenderAsync 不会再次触发；thead 的 MutationObserver 也看不到行渲染。
        // 而数据行会把「操作」「完工」这类窄列的 th 撑开 → 必须补一次同步，
        // 否则默认打开（未强刷）时分组栏停留在首帧量到的宽度、与字段错位。
        if (tableContainer) {
            var moTable = new MutationObserver(function () {
                requestAnimationFrame(syncGroupWidths);
            });
            moTable.observe(tableContainer, { childList: true, subtree: true });
            wrapper._groupTableMo = moTable;
        }

        // 首屏兜底：字体/图标加载、行数据首次渲染都可能晚于首帧
        [0, 80, 250, 600, 1200].forEach(function (ms) {
            setTimeout(syncGroupWidths, ms);
        });
        if (document.fonts && document.fonts.ready) {
            document.fonts.ready.then(function () { requestAnimationFrame(syncGroupWidths); });
        }
    } else {
        // 非首次调用：重新同步一次
        requestAnimationFrame(syncGroupWidths);
    }

    return true;
};

// ============================================================
// 数值列表头居中：让表头与数值数据格对齐到同一列线
// ------------------------------------------------------------
// 背景：app.css 全局把 th 强制 text-align:left（!important），而数值数据格
//       由各页 GetAlignClass / IsNumericColumn 加上 .text-center
//       （.mud-table-cell.text-center 特异性 (0,2,0) 高于 .auto-table th (0,1,1)）
//       → 数据居中、表头仍靠左，视觉上表头文字与数值不在同一列。
// 做法：对每张表按索引把「首行数据 td 的 text-center」复制给「thead 末行 th」。
//       只增删 class、不改内联样式；含手写表头的配置页同样生效。
// 观察器只监听 childList/subtree（不监听 attributes），自身改 class 不会自激。
// ============================================================
window.syncTableHeaderAlign = function () {
    var tables = document.querySelectorAll(
        'table.mud-table-root, table.auto-table, table.edit-table, table.compact-table, table.pg-center-table');
    for (var t = 0; t < tables.length; t++) {
        var table = tables[t];
        var thead = table.querySelector('thead');
        var tbody = table.querySelector('tbody');
        if (!thead || !tbody) continue;

        var headerRows = thead.querySelectorAll('tr');
        if (headerRows.length === 0) continue;
        var ths = headerRows[headerRows.length - 1].cells;
        if (ths.length === 0) continue;

        var firstRow = tbody.querySelector('tr');
        if (!firstRow) continue;
        var tds = firstRow.cells;

        // 空数据行（单格 colspan）或列数不匹配时保持原样，不做猜测
        if (tds.length !== ths.length) continue;

        for (var i = 0; i < ths.length; i++) {
            var wantCenter = tds[i].classList.contains('text-center');
            var hasCenter = ths[i].classList.contains('text-center');
            if (wantCenter && !hasCenter) {
                ths[i].classList.add('text-center');
            } else if (!wantCenter && hasCenter) {
                ths[i].classList.remove('text-center');
            }
        }
    }
};

(function () {
    if (window.__headerAlignInstalled) return;
    window.__headerAlignInstalled = true;

    var pending = null;
    function schedule() {
        if (pending) return;
        pending = setTimeout(function () {
            pending = null;
            try { window.syncTableHeaderAlign(); } catch (e) { }
        }, 60);
    }

    function install() {
        new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true });
        schedule();
        if (document.fonts && document.fonts.ready) {
            document.fonts.ready.then(schedule);
        }
    }

    if (document.body) {
        install();
    } else {
        document.addEventListener('DOMContentLoaded', install);
    }
})();

// ============================================================
// 表头均衡折行（2026-12-24 全局）
// ------------------------------------------------------------
// 背景：app.css 的 text-wrap: balance 是浏览器的近似算法（窄列下 Chrome 的
//       二分最小行宽 + overflow-wrap 组合会给出 3+1+2 这类不均衡折行），
//       无法稳定保证「6 字折 3 行 = 2+2+2」「4 字 = 2+2」。
// 做法：按「列实际可用宽度 + 真实字宽」（canvas 测量）算出最少行数，
//       再用 DP 把文字均分到各行（最小化最大行宽），把换行符写进文本并加
//       .th-balanced（white-space: pre-line）。纯 CSS 的 balance 仍作兜底。
// 范围：thead 内只含文本的容器（无 <br>、无元素子节点）；含图标/筛选按钮的 th
//       由内层文本 span 承担，不受影响；.th-two-line（HeaderLines 显式换行）跳过；
//       纯英文/数字标签不处理（避免拆单词）。
// 幂等：结果与当前文本相同则不重写；Blazor 重渲染破坏 class/文本后重新计算。
// ============================================================
(function () {
    if (window.__headerBalanceInstalled) return;
    window.__headerBalanceInstalled = true;

    var CJK_RE = /[\u2E80-\u9FFF\uF900-\uFAFF\uFF00-\uFFEF]/;
    var ARROW_RE = /^[▼▲↑↓▷◁]+$/;

    // 拆分不可断行单元：中文逐字、连续 ASCII 成一个词、空白单独；
    // 排序箭头（▼/▲ 等）与前一个单元合并，避免箭头单独占一行
    function splitUnits(text) {
        var units = [], buf = '';
        for (var i = 0; i < text.length; i++) {
            var ch = text[i];
            if (ch === ' ' || ch === '\t' || ch === '\u3000') {
                if (buf) { units.push(buf); buf = ''; }
                units.push(' ');
            } else if (CJK_RE.test(ch)) {
                if (buf) { units.push(buf); buf = ''; }
                units.push(ch);
            } else {
                buf += ch;
            }
        }
        if (buf) units.push(buf);
        var merged = [];
        for (var j = 0; j < units.length; j++) {
            if (ARROW_RE.test(units[j])
                && merged.length > 0 && merged[merged.length - 1] === ' ') {
                merged.pop();
                merged[merged.length - 1] += ' ' + units[j];
            } else {
                merged.push(units[j]);
            }
        }
        return merged;
    }

    // 贪心折行得到的行数（即「自然换行」最少需要几行）
    function greedyLineCount(widths, avail) {
        var n = 1, cur = 0;
        for (var i = 0; i < widths.length; i++) {
            if (cur > 0 && cur + widths[i] > avail + 0.5) { n++; cur = 0; }
            cur += widths[i];
        }
        return n;
    }

    // 把 units 分成 n 行：每行宽 ≤ avail，最小化最大行宽（DP）。无解返回 null
    function splitBalanced(units, widths, n, avail) {
        var m = units.length;
        if (n <= 0 || m < n) return null;
        var prefix = [0];
        for (var i = 0; i < m; i++) prefix.push(prefix[i] + widths[i]);
        var INF = Infinity, dp = [], cut = [];
        for (var j = 0; j <= n; j++) {
            dp.push(new Array(m + 1).fill(INF));
            cut.push(new Array(m + 1).fill(-1));
        }
        dp[0][0] = 0;
        for (var jj = 1; jj <= n; jj++) {
            for (var i2 = 1; i2 <= m; i2++) {
                for (var k = jj - 1; k < i2; k++) {
                    var w = prefix[i2] - prefix[k];
                    if (w > avail + 0.5) continue;
                    var cost = Math.max(dp[jj - 1][k], w);
                    // <=：同代价时取更靠后的切点（后面的行短、前面的行先填满），
                    //     5 字 3 行 → 2+2+1 而不是 1+2+2
                    if (cost <= dp[jj][i2]) { dp[jj][i2] = cost; cut[jj][i2] = k; }
                }
            }
        }
        if (!isFinite(dp[n][m])) return null;
        var lines = [], cur = m;
        for (var j3 = n; j3 >= 1; j3--) {
            var prev = cut[j3][cur];
            if (prev < 0) return null;
            var line = units.slice(prev, cur).join('').trim();
            if (!line) return null;
            lines.unshift(line);
            cur = prev;
        }
        return lines;
    }

    // 收集 th 内「仅含文本/注释节点」的文本容器（无元素子节点、无 <br>）
    function textContainers(th) {
        var result = [];
        var walker = document.createTreeWalker(th, NodeFilter.SHOW_TEXT);
        var node;
        while ((node = walker.nextNode())) {
            if (!node.nodeValue || !node.nodeValue.trim()) continue;
            var el = node.parentElement;
            if (!el || result.indexOf(el) !== -1) continue;
            var hasEl = false;
            var nonEmptyTexts = 0;
            for (var c = el.firstChild; c; c = c.nextSibling) {
                if (c.nodeType === 1) {
                    hasEl = true; // 含 <br> / 图标 / 子元素一律跳过
                    break;
                }
                if (c.nodeType === 3 && c.nodeValue && c.nodeValue.trim()) nonEmptyTexts++;
            }
            if (hasEl) continue;
            // 多文本节点（2026-12-24）：Blazor 把列标题与排序箭头（" ▲"/" ▼"）渲染为各自的文本节点。
            // setTextNodes 会把后续节点清空、文本并入首个节点，而 Blazor 下次排序更新仍写回原箭头节点
            // → 箭头反复累积（"列标题 ▲ ▼ ▲"）。多节点容器一律跳过，退回 CSS 折行兜底。
            if (nonEmptyTexts > 1) continue;
            result.push(el);
        }
        return result;
    }

    // 仅改文本节点（保留元素/注释节点，避免破坏 Blazor 的 DOM 标记）
    function setTextNodes(el, value) {
        var first = null, others = [];
        for (var c = el.firstChild; c; c = c.nextSibling) {
            if (c.nodeType !== 3) continue;
            if (!first && c.nodeValue.trim().length > 0) first = c; else others.push(c);
        }
        if (!first) return false;
        if (first.nodeValue !== value) first.nodeValue = value;
        for (var i = 0; i < others.length; i++) {
            if (others[i].nodeValue !== '') others[i].nodeValue = '';
        }
        return true;
    }

    // 内层元素显式 px 宽度（表头内层 div 常带 style="width:60px"，表格会把外层 th 拉伸得更宽）
    function explicitPxWidth(elm) {
        if (!elm || !elm.style) return 0;
        var w = (elm.style.width || '').trim();
        if (!/px$/i.test(w)) return 0;
        var v = parseFloat(w);
        return isFinite(v) && v > 0 ? v : 0;
    }

    // 计算 el 可用的内容宽度：th 内容宽逐层扣掉 padding/border/gap/兄弟元素
    function availWidthFor(el, th) {
        var cs = getComputedStyle(th);
        var avail = th.clientWidth - (parseFloat(cs.paddingLeft) || 0) - (parseFloat(cs.paddingRight) || 0);
        // 内层显式宽度约束（2026-12-24）：表格布局会把 th 拉伸得比内层 div 宽，
        // 单看 th.clientWidth 会高估可用宽度 → 误判「一行放得下」而不写换行，
        // 回退浏览器 text-wrap: balance 近似算法（出现 3+1+2 之类不均衡折行）。
        // 此时以内层元素自身内容宽度收紧。el 为 shrink-to-fit（无显式宽度）时 clientWidth
        // 随折行结果变化，不收紧，避免测量结果来回摆动。
        if (el !== th) {
            var elW = explicitPxWidth(el);
            if (elW > 0) {
                var ecs = getComputedStyle(el);
                var eown = el.clientWidth - (parseFloat(ecs.paddingLeft) || 0) - (parseFloat(ecs.paddingRight) || 0);
                if (eown > 0 && eown < avail) avail = eown;
            }
        }
        var cur = el;
        while (cur && cur !== th) {
            var p = cur.parentElement;
            if (!p) break;
            var ps = getComputedStyle(p);
            var gap = parseFloat(ps.columnGap) || parseFloat(ps.gap) || 0;
            var pPadL = parseFloat(ps.paddingLeft) || 0;
            var pPadR = parseFloat(ps.paddingRight) || 0;
            if (p !== th) {
                avail -= pPadL + pPadR
                       + (parseFloat(ps.borderLeftWidth) || 0) + (parseFloat(ps.borderRightWidth) || 0);
                if (explicitPxWidth(p) > 0) {
                    var pown = p.clientWidth - pPadL - pPadR;
                    if (pown > 0 && pown < avail) avail = pown;
                }
            }
            for (var c = p.firstElementChild; c; c = c.nextElementSibling) {
                if (c === cur) continue;
                avail -= c.getBoundingClientRect().width + gap;
            }
            cur = p;
        }
        return avail;
    }

    // 用 Range 逐字测量真实渲染字宽（canvas 字体回退与页面不一致，会偏小）。
    // 调用前 el 的文本已被置为单行 text，且仅含一个文本节点（textContainers 已保证无元素子节点）
    function measureUnitWidths(el, units) {
        var node = null;
        for (var c = el.firstChild; c; c = c.nextSibling) {
            if (c.nodeType === 3 && c.nodeValue.length) { node = c; break; }
        }
        if (!node) return null;
        if (node.nodeValue.replace(/\s+/g, '') !== units.join('').replace(/\s+/g, '')) return null;
        var range = document.createRange();
        var widths = [], pos = 0;
        for (var i = 0; i < units.length; i++) {
            var u = units[i], w = 0;
            for (var k = 0; k < u.length; k++) {
                var start = pos + k;
                // 与单行 text 的长度对齐（规范化空白可能与原文有差，越界则放弃）
                if (start + 1 > node.nodeValue.length) return null;
                range.setStart(node, start);
                range.setEnd(node, start + 1);
                w += range.getBoundingClientRect().width;
            }
            widths.push(w);
            pos += u.length;
        }
        return widths;
    }

    function applyResult(el, result) {
        if (el.textContent !== result) setTextNodes(el, result);
        if (result.indexOf('\n') >= 0) el.classList.add('th-balanced');
        else el.classList.remove('th-balanced');
    }

    function balanceElement(el, th) {
        var raw = el.dataset.bhText !== undefined ? el.dataset.bhText : el.textContent;
        // 文本被外部改写（Blazor 复用 th 节点换了列名）→ 以当前文本为准，丢弃旧缓存
        if (el.dataset.bhText !== undefined
            && el.textContent.replace(/\s+/g, '') !== raw.replace(/\s+/g, '')) {
            raw = el.textContent;
            delete el.dataset.bhText;
            delete el.dataset.bhAvail;
            delete el.dataset.bhResult;
        }
        if (!CJK_RE.test(raw)) return;
        // 去掉之前写入的换行符（dataset 丢失时 textContent 可能带 \n），再规范空白
        var text = raw.replace(/[\r\n]+/g, '').replace(/[ \t\u3000]+/g, ' ').trim();
        if (!text) return;
        var units = splitUnits(text);
        if (units.length <= 1) return;

        var avail = availWidthFor(el, th);
        if (avail <= 0) return;
        var availKey = String(Math.round(avail * 2) / 2);

        // 缓存命中（同一文本 + 同一可用宽度）→ 直接复用上次分行，不重复测量
        if (el.dataset.bhText === text && el.dataset.bhAvail === availKey
            && el.dataset.bhResult !== undefined) {
            applyResult(el, el.dataset.bhResult);
            return;
        }

        // 先恢复成单行原文，保证逐字 Range 测量的文本内容与 units 一一对应
        if (el.textContent !== text) setTextNodes(el, text);
        el.classList.remove('th-balanced');

        var widths = measureUnitWidths(el, units);
        if (!widths) return;
        var natural = 0;
        for (var i = 0; i < widths.length; i++) natural += widths[i];

        var result;
        // Range 逐字测量与整行排版存在 ~0.15px/字的亚像素误差，留 1.5px 安全余量，
        // 宁可多折一行也不出现「算出来放得下、实际又被浏览器折一次」的错乱行序
        var eff = avail - 1.5;
        if (natural <= eff) {
            result = text; // 一行放得下 → 不加人为换行
        } else {
            var n = greedyLineCount(widths, eff);
            var lines = splitBalanced(units, widths, n, eff)
                || splitBalanced(units, widths, greedyLineCount(widths, avail), avail);
            if (!lines) return; // 有单元超列宽 / 无解 → 保持原样（退回 CSS balance）
            result = lines.join('\n');
        }

        el.dataset.bhText = text;
        el.dataset.bhAvail = availKey;
        el.dataset.bhResult = result;
        applyResult(el, result);
    }

    var pending = null;
    function run() {
        pending = null;
        try {
            var theads = document.querySelectorAll('thead.mud-table-head');
            for (var t = 0; t < theads.length; t++) {
                var thead = theads[t];
                if (thead.dataset.bhObserved !== 'true') {
                    thead.dataset.bhObserved = 'true';
                    // 表头 class/style 被 Blazor 重渲染覆盖时重新计算（仅限表头范围，频率低）
                    (function (thd) {
                        var mo = new MutationObserver(function () { schedule(); });
                        mo.observe(thd, { attributes: true, attributeFilter: ['class', 'style'], subtree: true });
                        thd._bhMo = mo;
                    })(thead);
                }
                var ths = thead.querySelectorAll('th.mud-table-cell');
                for (var i = 0; i < ths.length; i++) {
                    var th = ths[i];
                    // 竖排表头（writing-mode: vertical-rl）不参与折行：
                    // 写入的换行符会被 pre-line 当成列内换行，竖排文字被拆成并排多列
                    if (th.classList.contains('pg-sec-th')) continue;
                    var containers = textContainers(th);
                    for (var k = 0; k < containers.length; k++) balanceElement(containers[k], th);
                }
            }
        } catch (e) { }
    }
    function schedule() {
        if (pending) return;
        pending = setTimeout(run, 60);
    }

        function install() {
        new MutationObserver(schedule).observe(document.body, { childList: true, subtree: true, characterData: true });
        window.addEventListener('resize', schedule);
        schedule();
        if (document.fonts && document.fonts.ready) document.fonts.ready.then(schedule);
    }
    if (document.body) install();
    else document.addEventListener('DOMContentLoaded', install);
})();

// 平滑滚动到指定选择器元素（卡片下钻筛选后定位到列表）
window.scrollToElement = function (selector) {
    var el = document.querySelector(selector);
    if (el) el.scrollIntoView({ behavior: 'smooth', block: 'start' });
};

