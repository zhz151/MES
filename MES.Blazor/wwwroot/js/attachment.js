// 问题照片附件辅助脚本：客户端压缩 + Blob URL 预览 + 释放
window.MES = window.MES || {};

(function () {
    var objectUrls = [];

    // 客户端压缩：按最长边限制尺寸并转 JPEG，返回 base64 字符串（不含 data: 前缀）
    // maxBytes（可选）：目标字节上限。编码后实测字节数，超限则逐步降 JPEG 质量（每次 -0.1，最低 0.4），
    //   某尺寸下最低质量仍超限则等比降尺寸（×0.8）重来，直到达标或最长边降到约 400px 为止。
    //   每轮都从原始位图重绘，不叠加 JPEG 代际损失。
    // 返回 { data: base64, fileName: string, contentType: string } ；失败返回 null
    window.MES.compressImage = function (file, maxSize, quality, maxBytes) {
        return new Promise(function (resolve) {
            if (!file || !file.type || file.type.indexOf('image/') !== 0) {
                resolve(null);
                return;
            }
            maxSize = maxSize || 1600;
            quality = quality || 0.8;

            var reader = new FileReader();
            reader.onload = function (e) {
                var img = new Image();
                img.onload = function () {
                    var w = img.width, h = img.height;
                    var longEdge = Math.max(w, h);
                    var canvas = document.createElement('canvas');
                    var ctx = canvas.getContext('2d');

                    // 按缩放比例重绘到画布（白底填充，避免 PNG 透明区转 JPEG 变黑）
                    var prepare = function (s) {
                        var cw = Math.max(1, Math.round(w * s)), ch = Math.max(1, Math.round(h * s));
                        canvas.width = cw; canvas.height = ch;
                        ctx.fillStyle = '#ffffff';
                        ctx.fillRect(0, 0, cw, ch);
                        ctx.drawImage(img, 0, 0, cw, ch);
                    };

                    // 用当前画布编码并实测字节数（base64 长度 × 3/4）
                    var encodeAt = function (q) {
                        var dataUrl = canvas.toDataURL('image/jpeg', q);
                        var comma = dataUrl.indexOf(',');
                        return {
                            url: dataUrl,
                            bytes: Math.ceil((dataUrl.length - comma - 1) * 3 / 4)
                        };
                    };

                    var done = function (dataUrl) {
                        var base64 = dataUrl.split(',')[1];
                        var name = (file.name || 'photo').replace(/\.[^.]+$/, '') + '.jpg';
                        resolve({ data: base64, fileName: name, contentType: 'image/jpeg' });
                    };

                    var scale = Math.min(1, maxSize / longEdge);

                    // 未指定字节上限：保持原行为（单次编码）
                    if (!maxBytes) {
                        prepare(scale);
                        done(encodeAt(quality).url);
                        return;
                    }

                    var startPercent = Math.round(quality * 100);
                    var best = null;
                    var s = scale;
                    // 最多 6 轮降尺寸（1600 → 约 400px），每轮质量从起点降到 0.4
                    for (var round = 0; round < 6; round++) {
                        prepare(s);
                        for (var p = startPercent; p >= 40; p -= 10) {
                            var r = encodeAt(p / 100);
                            if (!best || r.bytes < best.bytes) best = r;
                            if (r.bytes <= maxBytes) { done(r.url); return; }
                        }
                        // 最低质量仍超限 → 等比降尺寸后重试；最长边已到下限则放弃
                        if (Math.round(longEdge * s) <= 400) break;
                        s = s * 0.8;
                    }
                    // 兜底：返回循环中体积最小的结果（极端异常画面才可能走到这里）
                    done(best.url);
                };
                img.onerror = function () { resolve(null); };
                img.src = e.target.result;
            };
            reader.onerror = function () { resolve(null); };
            reader.readAsDataURL(file);
        });
    };

    // 触发隐藏的 <input type="file"> 选择框
    window.MES.clickElement = function (el) {
        if (el) el.click();
    };

    // 读取 <input type="file"> 选中的图片并逐张压缩，返回 [{data, fileName, contentType}]；读完清空 input
    window.MES.readCompressedFiles = async function (inputElement, maxSize, quality, maxBytes) {
        var out = [];
        if (!inputElement || !inputElement.files) return out;
        for (var i = 0; i < inputElement.files.length; i++) {
            var r = await window.MES.compressImage(inputElement.files[i], maxSize, quality, maxBytes);
            if (r) out.push(r);
        }
        inputElement.value = '';
        return out;
    };

    // base64 → Blob URL（用于 <img src> 预览，支持缩略图与原图复用同一 URL）
    window.MES.base64ToObjectUrl = function (base64, contentType) {
        try {
            var byteCharacters = atob(base64);
            var byteNumbers = new Array(byteCharacters.length);
            for (var i = 0; i < byteCharacters.length; i++) {
                byteNumbers[i] = byteCharacters.charCodeAt(i);
            }
            var blob = new Blob([new Uint8Array(byteNumbers)], { type: contentType || 'image/jpeg' });
            var url = URL.createObjectURL(blob);
            objectUrls.push(url);
            return url;
        } catch (e) {
            console.error('生成图片预览失败:', e);
            return null;
        }
    };

    // 释放所有已创建的 Blob URL（页面离开时调用，防内存泄漏）
    window.MES.revokeAllObjectUrls = function () {
        for (var i = 0; i < objectUrls.length; i++) {
            try { URL.revokeObjectURL(objectUrls[i]); } catch (e) { }
        }
        objectUrls = [];
    };
})();
