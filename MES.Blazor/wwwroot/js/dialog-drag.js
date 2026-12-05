// 对话框拖动（2026-12）：让 MudBlazor 弹窗可通过标题栏拖动，便于边查边看。
// 做法：全局事件委托（capture），仅当按下的元素位于 .mud-dialog-title 且不属于按钮/输入类控件时，
//      对该标题所在的 .mud-dialog 施加 transform: translate(dx,dy) 偏移。
// 说明：
//  · 不改变对话框自身的定位/层级，仅平移视觉位置；每次打开为新的 DOM 元素，偏移自动归零。
//  · 标题栏内的按钮（如右上角关闭 ✕）不做拖动，避免遮挡点击。
//  · 使用 Pointer 事件，同时兼顾鼠标与触屏（触屏拖动标题栏即可）。
(function () {
    if (window.__mesDialogDragInstalled) return;
    window.__mesDialogDragInstalled = true;

    var INTERACTIVE = 'button, a, input, select, textarea, .mud-button-root, .mud-icon-button';

    var active = null;

    function onPointerDown(e) {
        if (e.button !== undefined && e.button !== 0) return; // 仅左键/主触点
        var title = e.target && e.target.closest ? e.target.closest('.mud-dialog-title') : null;
        if (!title) return;
        if (e.target.closest(INTERACTIVE)) return; // 标题内控件不拖动
        var dialog = title.closest('.mud-dialog');
        if (!dialog) return;

        var base = dialog.__mesDrag || { x: 0, y: 0 };
        active = {
            dialog: dialog,
            startX: e.clientX,
            startY: e.clientY,
            originX: base.x,
            originY: base.y,
            moved: false
        };
        // ⚠️ 关键：MudBlazor 6.19 的 .mud-dialog 带 `animation: mud-open-dialog-center .1s ... both`，
        // 该动画会持续作用在 transform 上（fill-mode=both），CSS 动画优先级高于内联样式 →
        // 不先禁用动画，内联 transform 完全不生效（表现为「拖不动」）。
        dialog.style.animation = 'none';
        dialog.style.webkitAnimation = 'none';
        dialog.style.transition = 'none';
        dialog.style.cursor = 'move';
        e.preventDefault(); // 阻止拖动时选中文字
    }

    function onPointerMove(e) {
        if (!active) return;
        if (e.buttons === 0) { onPointerUp(); return; } // 在窗口外松开时补收尾，避免「粘住」
        var dx = e.clientX - active.startX;
        var dy = e.clientY - active.startY;
        if (!active.moved && Math.abs(dx) + Math.abs(dy) < 3) return; // 3px 死区，保留标题点击语义
        active.moved = true;
        var x = active.originX + dx;
        var y = active.originY + dy;
        active.dialog.__mesDrag = { x: x, y: y };
        active.dialog.style.transform = 'translate(' + x + 'px,' + y + 'px)';
        document.body.style.userSelect = 'none';
    }

    function onPointerUp() {
        if (!active) return;
        active.dialog.style.transition = '';
        active.dialog.style.cursor = '';
        if (active.moved) document.body.style.userSelect = '';
        active = null;
    }

    document.addEventListener('pointerdown', onPointerDown, true);
    document.addEventListener('pointermove', onPointerMove, true);
    document.addEventListener('pointerup', onPointerUp, true);
    document.addEventListener('pointercancel', onPointerUp, true);
})();
