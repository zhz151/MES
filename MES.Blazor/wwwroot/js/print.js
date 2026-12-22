// 下载文件（Base64 → Blob URL → 触发下载）
window.downloadFile = function (base64, fileName) {
    try {
        const byteCharacters = atob(base64);
        const byteNumbers = new Array(byteCharacters.length);
        for (let i = 0; i < byteCharacters.length; i++) {
            byteNumbers[i] = byteCharacters.charCodeAt(i);
        }
        const byteArray = new Uint8Array(byteNumbers);
        const blob = new Blob([byteArray], { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = fileName;
        document.body.appendChild(a);
        a.click();
        document.body.removeChild(a);
        URL.revokeObjectURL(url);
    } catch (e) {
        console.error('下载失败:', e);
        showPrintNotice('下载失败：' + ((e && e.message) ? e.message : '未知错误'), 'error', '下载失败');
    }
};

// 格式化打印时间（yyyy-MM-dd HH:mm，与后端 PDF 页脚一致）
function formatPrintDateTime(d) {
    var y = d.getFullYear();
    var m = ('0' + (d.getMonth() + 1)).slice(-2);
    var day = ('0' + d.getDate()).slice(-2);
    var hh = ('0' + d.getHours()).slice(-2);
    var mi = ('0' + d.getMinutes()).slice(-2);
    return y + '-' + m + '-' + day + ' ' + hh + ':' + mi;
}

// 打印二维码标签（工位/设备/员工通用；二维码放大便于张贴，无标题/打印日期）
// 2026-08-29 改为本地生成：POST 后端批量二维码端点（api/scan/qr-codes，QRCoder 生成 PNG），不再依赖外部在线二维码服务
window.MES = window.MES || {};
window.MES.printQrCodes = function (codes) {
    if (!codes || codes.length === 0) return;

    // 构造 API 基地址：优先 MES_API_URL（解决开发环境 Blazor 与 API 端口不一致），兜底当前 origin
    var origin = window.location.origin;
    var apiBase = window.MES_API_URL || origin;
    var apiUrl = apiBase + '/api/scan/qr-codes';

    // 读取 JWT 令牌（与 AuthHttpClient 共用 localStorage，Blazored.LocalStorage 存的是 JSON 格式需 parse）
    var raw = localStorage.getItem('authToken');
    var token = null;
    if (raw) {
        try { token = JSON.parse(raw); } catch (e) { token = raw; }
    }
    var headers = { 'Content-Type': 'application/json' };
    if (token) {
        headers['Authorization'] = 'Bearer ' + token;
    }

    fetch(apiUrl, {
        method: 'POST',
        headers: headers,
        body: JSON.stringify({ Codes: codes })
    })
    .then(function (r) {
        if (!r.ok) {
            // 后端 BusinessException 返回 400 + ApiResponse<object>.message，解析出友好提示
            return r.json().then(function (envelope) {
                var msg = (envelope && envelope.message) ? envelope.message : ('HTTP ' + r.status);
                throw new Error(msg);
            }, function () {
                throw new Error('HTTP ' + r.status);
            });
        }
        return r.json().then(function (envelope) {
            if (!envelope || !envelope.success || !envelope.data || envelope.data.length === 0) {
                throw new Error(envelope && envelope.message || '响应格式异常');
            }
            var rows = envelope.data.map(function (base64, index) {
                var code = codes[index] || '';
                return '<div style="display:inline-block; text-align:center; margin:10px; padding:10px; border:1px dashed #999;">' +
                    '<img src="data:image/png;base64,' + base64 + '" alt="' + code + '" style="width:480px;height:480px;" />' +
                    '<div style="margin-top:8px; font-size:14px; font-weight:bold;">' + code + '</div>' +
                    '</div>';
            }).join('');

            var html = '<html><head>' +
                '<style>' +
                '@page{size:landscape;margin:10mm;}' +
                'body{text-align:center;font-family:sans-serif;}' +
                '</style></head><body>' +
                '<div>' + rows + '</div>' +
                '<script>window.onload=function(){window.print();}<' + '/script>' +
                '</body></html>';

            var w = window.open('', '_blank');
            if (!w) {
                showPrintNotice('浏览器阻止了弹窗，请允许后重试', 'error');
                return;
            }
            w.document.write(html);
            w.document.close();
        });
    })
    .catch(function (e) {
        console.error('二维码生成失败:', e);
        var msg = (e && e.message) ? e.message : '未知错误';
        showPrintNotice('二维码生成失败：' + msg, 'error');
    });
};

// 「系统-打印配置」统一标题：全局前缀 + 细类覆盖（细类按默认标题精确匹配）
// 由 Blazor DisplayMapPreloader / 打印配置页保存后调用 window.setPrintTitleConfig(prefix, overrides)
window._printTitlePrefix = '';
window._printTitleOverrides = {};
window.setPrintTitleConfig = function (prefix, overrides) {
    window._printTitlePrefix = prefix || '';
    window._printTitleOverrides = overrides || {};
};
function applyPrintTitle(title) {
    if (!title) return '';
    var resolved = title;
    var overrides = window._printTitleOverrides || {};
    if (Object.prototype.hasOwnProperty.call(overrides, title) && overrides[title]) {
        resolved = overrides[title];
    }
    var prefix = window._printTitlePrefix || '';
    if (prefix && resolved.slice(0, prefix.length).toLowerCase() !== prefix.toLowerCase()) {
        resolved = prefix + resolved;
    }
    return resolved;
}

// 「系统-打印配置」统一页脚（HTML 打印）：打印人 + 打印时间（同 PDF 文案；HTML 不做页码）
window._printOperator = '';
window._printShowOperator = true;
window._printShowPrintTime = true;
window.setPrintFooterConfig = function (operatorName, showOperator, showPrintTime) {
    window._printOperator = operatorName || '';
    window._printShowOperator = showOperator !== false;
    window._printShowPrintTime = showPrintTime !== false;
};
function buildPrintFooterText(d) {
    var parts = [];
    if (window._printShowOperator) parts.push('打印人：' + (window._printOperator || 'system'));
    if (window._printShowPrintTime) parts.push('打印时间：' + formatPrintDateTime(d));
    return parts.join('　');
}

// 「系统-打印配置」列表打印约定（前端列数前置校验与后端 TablePrintHelper 同步）
window._printListLayout = { orientation: 'landscape', minFontSize: 8, showSequence: true };
window.setPrintListLayoutConfig = function (orientation, minFontSize, showSequence) {
    var o = (orientation || '').toLowerCase() === 'portrait' ? 'portrait' : 'landscape';
    var f = parseInt(minFontSize, 10);
    if (isNaN(f) || f < 7) f = 7;
    if (f > 12) f = 12;
    window._printListLayout = { orientation: o, minFontSize: f, showSequence: showSequence !== false };
};
window.getPrintListMaxColumns = function () {
    var layout = window._printListLayout || { orientation: 'landscape', minFontSize: 8, showSequence: true };
    var available = layout.orientation === 'portrait' ? 555 : 802;
    var seqWidth = layout.showSequence ? 28 : 0;
    var minColWidth = 2 * layout.minFontSize + 8;
    return Math.floor((available - seqWidth) / minColWidth);
};

// 在新窗口中打开打印 HTML
function openPrintWindow(html, title, pageOrientation) {
    var orientation = pageOrientation || 'landscape';
    var margin = orientation === 'portrait' ? '12mm 15mm' : '5mm 8mm';
    var resolvedTitle = title ? applyPrintTitle(title) : '';
    var footerText = buildPrintFooterText(new Date());
    var footerHtml = footerText
        ? '<div style="margin-top:10px;padding-top:6px;border-top:1px solid #999;text-align:left;font-size:14px;">' + footerText + '</div>'
        : '';
    var printWindow = window.open('', '_blank');
    if (!printWindow) {
        // 弹窗被浏览器拦截时 printWindow 为 null，直接访问会抛异常且无提示
        showPrintNotice('浏览器阻止了新窗口弹出，请允许本站弹出窗口后重试', 'error', '无法打印');
        return;
    }
    printWindow.document.write(
        '<html><head>' +
        '<title>' + (resolvedTitle || '打印') + '</title>' +
        '<style>' +
        '@page{size:' + orientation + ';margin:' + margin + ';}' +
        'body{font-family:\"Helvetica Neue\",Helvetica,Arial,sans-serif;padding:0;margin:0;}' +
        'h2{text-align:center;margin:6px 0 12px;font-size:22px;}' +
        'table{width:100%;border-collapse:collapse;font-size:17px;table-layout:auto;}' +
        'th,td{border:1px solid #333;padding:4px 6px;text-align:left;white-space:nowrap;word-break:normal;}' +
        'th{background-color:#e0e0e0;font-weight:600;}' +
        '.mud-table-cell{border:1px solid #333;padding:4px 6px;}' +
        '.mud-table-cell--right{text-align:right;}' +
        '.col-header-cell .mud-icon-root,.col-header-cell .th-label svg{display:none;}' +
        'tr{page-break-inside:avoid;}' +
        '@media print{body{-webkit-print-color-adjust:exact;print-color-adjust:exact;}}' +
        '[style*=\"display:none\"],[style*=\"display: none\"]{display:none!important;}' +
        '</style></head><body>' +
        '<h2>' + resolvedTitle + '</h2>' +
        html +
        footerHtml +
        '<script>window.print();window.close();<' + '/script>' +
        '</body></html>'
    );
    printWindow.document.close();
}

// 获取 DOM 表格的 HTML（供 C# 调用 printRawHtml 使用）
window.getTableHtml = function (containerSelector) {
    var container = document.querySelector(containerSelector);
    if (!container) return '';
    var table = container.querySelector('table');
    return table ? table.outerHTML : '';
};

// 获取任意 DOM 元素的 HTML（剔除 `.print-hide` 后代），供卡片块等富布局内容打印
// （getTableHtml 只取容器内第一张表，多处卡片块 / 多张表场景不适用）
window.getElementHtml = function (containerSelector) {
    var el = document.querySelector(containerSelector);
    if (!el) return '';
    var clone = el.cloneNode(true);
    var hidden = clone.querySelectorAll('.print-hide');
    for (var i = 0; i < hidden.length; i++) {
        hidden[i].parentNode.removeChild(hidden[i]);
    }
    return clone.outerHTML;
};

// 打印原始 HTML 表格内容（打印全部）
window.printRawHtml = function (htmlContent, title, pageOrientation) {
    if (!htmlContent) return;
    openPrintWindow(htmlContent, title, pageOrientation);
};

// 打印原始 HTML 并**连带当前页面样式表**（富布局页专用：订单进度树等依赖 scoped CSS / app.css 的页面）。
// ⚠️ 缘由（2026-10-16）：就地 `window.print()` 在「Edge × Debug 构建的 Blazor WASM」组合下会触发
//   Edge 打印预览自身缺陷 —— `TypeError: Cannot read properties of undefined (reading 'media_size')`
//   （Edge 的 edge://print/ WebUI 其 updateSettingsValues(e) 未保护参数 e 自身；见 docs/本机与线上发布差异待办.md
//   「环境问题注记」2026-09-13 条目）。而项目内十余处 printRawHtml 调用在同期 Debug+Edge 下均正常
//   —— 差别就在于 printRawHtml 是「另开纯 HTML 窗口、由该窗口自己的 onload 触发打印」，
//   不经过 Blazor 的 JS 互操作栈。
//   但纯 HTML 新窗口不带任何样式表，富布局会散架 → 必须把当前页的
//     ① <link rel=stylesheet>（app.css / MES.Blazor.styles.css；Blazor scoped CSS 的 [b-xxx] 属性随 DOM
//        克隆一并保留，故 styles.css 里的规则照样命中）—— 用 .href 取绝对地址（新窗口是 about:blank，相对路径无效）
//     ② 内联 <style>（组件里手写的页面级规则，含 @media print 块：横向、底色保留、打印页脚显隐）
//   一并搬进新窗口。⚠️ 请勿把本函数改成「通用 printRawHtml」—— 原有十余处调用只打印裸表格，
//   带过去全站样式反而会改变它们现有的打印外观。
window.printRawHtmlWithStyles = function (htmlContent, title, pageOrientation) {
    if (!htmlContent) return;

    var orientation = pageOrientation || 'landscape';
    var printWindow = window.open('', '_blank');
    if (!printWindow) {
        showPrintNotice('浏览器阻止了弹窗，请允许后重试', 'error');
        return;
    }

    // 兜底 @page（页面级 <style> 里的 @page 若有更具体设置会随后覆盖）
    var head = '<style>@page{size:' + orientation + ';margin:8mm;}html,body{margin:0;padding:0;}</style>';

    var links = document.querySelectorAll('link[rel="stylesheet"]');
    for (var i = 0; i < links.length; i++) {
        head += '<link rel="stylesheet" href="' + links[i].href + '">';
    }

    var styles = document.querySelectorAll('style');
    for (var j = 0; j < styles.length; j++) {
        head += '<style>' + styles[j].innerHTML + '</style>';
    }

    printWindow.document.write(
        '<html><head>' +
        '<title>' + (applyPrintTitle(title) || '打印') + '</title>' +
        head +
        '</head><body>' + htmlContent +
        '<script>window.onload=function(){window.print();window.close();}<' + '/script>' +
        '</body></html>'
    );
    printWindow.document.close();
};

// ===== PDF 打印（fetch + Blob URL + iframe 同页覆盖层——标准做法）=====
// C# 传入 API 地址和 JSON 请求体，JS 直接 fetch 获取二进制 PDF

window.openPdfFromApi = function (apiUrl, jsonBody, skipColumnCheck) {
    // 列数前置校验：仅适用于「列表打印」（TablePrintHelper 单层平铺，列过多时各列被压到单字符放不下 → QuestPDF 布局冲突）。
    // 阈值与后端 TablePrintHelper 按「系统-打印配置」列表打印约定（方向/最小字号/序号列）实时计算同步（默认横向/8pt/带序号 = 32 列）。
    // 下列两类请求必须跳过校验（由调用方传第三参 skipColumnCheck=true）：
    //   1) 富布局/单据打印：请求也携带 Columns（如工艺卡的 ProcessCardColumnDef），但那些列只是"区块内字段布局参数"，分块/分行渲染不受 32 列限制；
    //   2) 不携带 Columns 的请求（单据/批量计划打印，json 为 "{}"）本就走不到此分支。
    if (!skipColumnCheck) {
        var MAX_PRINT_COLUMNS = window.getPrintListMaxColumns ? window.getPrintListMaxColumns() : 32;
        try {
            var reqBody = JSON.parse(jsonBody);
            var cols = reqBody.Columns || reqBody.columns;
            if (cols && Array.isArray(cols) && cols.length > MAX_PRINT_COLUMNS) {
                showPrintNotice('当前可见列过多（' + cols.length + ' 列，打印上限 ' + MAX_PRINT_COLUMNS + ' 列），请通过列显隐精简后再打印，或在「系统-打印配置」中调整列表打印最小字号/序号列', 'warning');
                return;
            }
        } catch (e) { }
    }

    // 修正 API 基地址：若 Blazor 端口与 API 端口不同，替换 origin
    var apiBase = window.MES_API_URL;
    if (apiBase) {
        var currentOrigin = window.location.origin;
        if (apiUrl.indexOf(currentOrigin + '/') === 0) {
            apiUrl = apiBase + apiUrl.substring(currentOrigin.length);
        }
    }

    // 读取 JWT 令牌（与 AuthHttpClient 共用 localStorage，Blazored.LocalStorage 存的是 JSON 格式需 parse）
    var raw = localStorage.getItem('authToken');
    var token = null;
    if (raw) {
        try { token = JSON.parse(raw); } catch (e) { token = raw; }
    }
    var headers = { 'Content-Type': 'application/json' };
    if (token) {
        headers['Authorization'] = 'Bearer ' + token;
    }

    fetch(apiUrl, {
        method: 'POST',
        headers: headers,
        body: jsonBody
    })
    .then(function (r) {
        if (!r.ok) {
            // 后端 BusinessException 返回 400 + ApiResponse<object>.message，解析出友好提示（如"打印列数过多…"）
            return r.json().then(function (envelope) {
                var msg = (envelope && envelope.message) ? envelope.message : ('HTTP ' + r.status);
                throw new Error(msg);
            }, function () {
                throw new Error('HTTP ' + r.status);
            });
        }
        var contentType = r.headers.get('content-type') || '';
        if (contentType.indexOf('application/pdf') !== -1) {
            // 端点直接返回 PDF 文件（如 TablePrintHelper）
            return r.arrayBuffer().then(function (buffer) {
                var blob = new Blob([buffer], { type: 'application/pdf' });
                var url = URL.createObjectURL(blob);
                showPdfOverlay(url);
            });
        } else {
            // 端点返回 JSON ApiResponse<string> 包裹的 Base64
            return r.json().then(function (envelope) {
                if (!envelope || !envelope.success || !envelope.data) {
                    throw new Error(envelope && envelope.message || '响应格式异常');
                }
                var base64 = envelope.data;
                var byteChars = atob(base64);
                var byteNums = new Array(byteChars.length);
                for (var i = 0; i < byteChars.length; i++) {
                    byteNums[i] = byteChars.charCodeAt(i);
                }
                var byteArr = new Uint8Array(byteNums);
                var blob = new Blob([byteArr], { type: 'application/pdf' });
                var url = URL.createObjectURL(blob);
                showPdfOverlay(url);
            });
        }
    })
    .catch(function (e) {
        console.error('PDF加载失败:', e);
        // 先移除可能残留的 PDF 覆盖层，避免异常后全屏面板残留盖住页面造成「卡死」观感
        var staleOverlay = document.getElementById('pdf-overlay');
        if (staleOverlay) staleOverlay.remove();
        var msg = (e && e.message) ? e.message : '未知错误';
        showPrintNotice('打印失败：' + msg + '\n请按 F12 查看详细错误', 'error');
    });
};

// 页面内警示覆盖层（列过多无法打印 / 打印失败等业务警示），替代原生 alert，样式醒目且可关闭
function showPrintNotice(message, level, titleText) {
    var existing = document.getElementById('print-notice-overlay');
    if (existing) {
        if (existing._closeNotice) existing._closeNotice();
        else existing.remove();
    }

    var color = level === 'error' ? '#d32f2f' : '#ed6c02';
    var overlay = document.createElement('div');
    overlay.id = 'print-notice-overlay';
    overlay.style.cssText = 'position:fixed;top:0;left:0;width:100%;height:100%;z-index:99999;background:rgba(0,0,0,0.45);display:flex;align-items:center;justify-content:center;padding:16px;box-sizing:border-box;';

    // 三条关闭通道：按钮 / 点击遮罩空白 / Esc（防止长消息卡片遮挡时用户无法关闭）
    function closeNotice() {
        document.removeEventListener('keydown', onKeyDown);
        overlay.remove();
    }
    function onKeyDown(e) {
        if (e.key === 'Escape') closeNotice();
    }
    document.addEventListener('keydown', onKeyDown);
    overlay.addEventListener('click', function (e) {
        if (e.target === overlay) closeNotice();
    });

    var box = document.createElement('div');
    // 限制卡片高度并在消息区内部滚动：后端异常文本可能极长（如 QuestPDF 布局调试树），
    // 不限制会把卡片撑出视口导致「我知道了」按钮不可见、无法关闭（2026-12-22 实测）
    box.style.cssText = 'background:#fff;border-radius:8px;padding:24px 28px;max-width:520px;max-height:85vh;display:flex;flex-direction:column;box-shadow:0 8px 24px rgba(0,0,0,0.25);text-align:center;font-family:sans-serif;box-sizing:border-box;';

    var title = document.createElement('div');
    title.textContent = titleText || (level === 'error' ? '打印失败' : '无法打印');
    title.style.cssText = 'font-size:18px;font-weight:bold;color:' + color + ';margin-bottom:12px;flex-shrink:0;';

    var msg = document.createElement('div');
    msg.textContent = message || '';
    msg.style.cssText = 'font-size:14px;color:#333;line-height:1.7;margin-bottom:18px;white-space:pre-line;word-break:break-all;overflow-y:auto;min-height:0;text-align:left;';

    var btn = document.createElement('button');
    btn.textContent = '我知道了';
    btn.style.cssText = 'padding:8px 28px;cursor:pointer;font-size:14px;background:' + color + ';color:#fff;border:none;border-radius:4px;flex-shrink:0;align-self:center;';
    btn.onclick = closeNotice;
    overlay._closeNotice = closeNotice;

    box.appendChild(title);
    box.appendChild(msg);
    box.appendChild(btn);
    overlay.appendChild(box);
    document.body.appendChild(overlay);
}

function showPdfOverlay(url) {
    var existing = document.getElementById('pdf-overlay');
    if (existing) existing.remove();

    // 覆盖层
    var overlay = document.createElement('div');
    overlay.id = 'pdf-overlay';
    overlay.style.cssText = 'position:fixed;top:0;left:0;width:100%;height:100%;z-index:99999;background:#fff;display:flex;flex-direction:column;';

    // 工具栏
    var toolbar = document.createElement('div');
    toolbar.style.cssText = 'background:#f0f0f0;padding:6px 16px;display:flex;align-items:center;gap:8px;border-bottom:1px solid #ccc;flex-shrink:0;';

    var closeBtn = document.createElement('button');
    closeBtn.textContent = '✕ 关闭';
    closeBtn.style.cssText = 'padding:4px 16px;cursor:pointer;font-size:13px;background:#f44336;color:#fff;border:none;border-radius:3px;';
    closeBtn.onclick = function () {
        overlay.remove();
        URL.revokeObjectURL(url);
    };

    var printBtn = document.createElement('button');
    printBtn.textContent = '打印';
    printBtn.style.cssText = 'padding:4px 16px;cursor:pointer;font-size:13px;background:#1565C0;color:#fff;border:none;border-radius:3px;';
    printBtn.onclick = function () {
        var iframe = document.getElementById('pdf-viewer-frame');
        if (iframe) try { iframe.contentWindow.print(); } catch (ex) { }
    };

    toolbar.appendChild(closeBtn);
    toolbar.appendChild(document.createTextNode(' '));
    toolbar.appendChild(printBtn);

    // iframe
    var iframe = document.createElement('iframe');
    iframe.id = 'pdf-viewer-frame';
    iframe.src = url;
    iframe.style.cssText = 'flex:1;border:none;width:100%;';

    overlay.appendChild(toolbar);
    overlay.appendChild(iframe);
    document.body.appendChild(overlay);
}

// 从 Blazor 启动时注入 API 基地址（解决开发环境端口不一致问题）
window.MES_setApiUrl = function (url) {
    window.MES_API_URL = url;
};
