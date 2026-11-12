# ============================================================
#  copy-to-local.ps1  —  MES 大文件「服务器 -> 本机」分块搬运
# ------------------------------------------------------------
#  ENCODING WARNING: this file MUST stay UTF-8 *WITH BOM*.
#  Windows PowerShell 5.1 reads a BOM-less .ps1 as ANSI(GBK);
#  the Chinese comments below would then swallow line endings
#  and the following line would silently NOT execute.
#  (Same root cause as the 2026-09-14 deploy-script incident.)
#  Check with:  head -c 3 file | od -c   -> must be 357 273 277
# ------------------------------------------------------------
#  在哪跑 : 【服务器】的 RDP 会话窗口里（提示符 C:\Users\Administrator>）
#  为什么 : RDP 驱动器重定向对上百 MB 的文件会静默截断
#           （Explorer 断在 16 MB 整、robocopy /J 断在 ~4 MB，实测两连败）
#           -> 切成小片逐片写 + 回读校验 + 重试，本机再拼回
#  怎么用 : 只改下面 $FileName，整段粘进 PowerShell 回车
#           或另存为 .ps1 后 powershell -File copy-to-local.ps1
#  配套   : 见文件末尾打印的「本机 git bash」步骤
# ============================================================

# -------- 只改这一行 --------
$FileName = 'MES_FULL_20260926.bak'
# ----------------------------

$SrcDir    = 'C:\MSSQL\Backup'                   # 服务器上的源目录
$ClientDir = 'E:\日常事务\MES26091801'            # 本机最终归档目录（仅用于打印提示）
$ChunkDir  = '\\tsclient\E\日常事务\bakchunks'     # 本机分块落地目录（走 RDP 重定向）
$ChunkMB   = 2                                   # 每片 MB（仍失败就降到 1 或 0.5）
$Retry     = 6                                   # 每片最多重试次数

# ---------- 防呆：确认在服务器上 + 重定向可用 ----------
if (-not (Test-Path $SrcDir)) {
    throw "【跑错机器】找不到 $SrcDir —— 本脚本必须在服务器的 RDP 会话（Administrator 提示符）里运行"
}
$src = Join-Path $SrcDir $FileName
if (-not (Test-Path -LiteralPath $src)) {
    throw "【源文件不存在】$src"
}
if (-not (Test-Path '\\tsclient\E\')) {
    throw '【没有重定向】\\tsclient\E 不可达 —— 检查 RDP 是否勾选了本地驱动器重定向'
}

$total = (Get-Item -LiteralPath $src).Length
Write-Host ("源文件 : {0}" -f $src)
Write-Host ("大小   : {0} 字节" -f $total)
Write-Host ("分块落 : {0}" -f $ChunkDir)
Write-Host ''

# ---------- 清理旧分块 ----------
if (Test-Path $ChunkDir) { Remove-Item $ChunkDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $ChunkDir | Out-Null

$CH  = [int]($ChunkMB * 1MB)
$sha = [System.Security.Cryptography.SHA256]::Create()
$fs  = [IO.File]::OpenRead($src)
$buf = New-Object byte[] $CH
$i = 0; $written = 0
$manifest = New-Object 'System.Collections.Generic.List[string]'
$manifest.Add('name,length,sha256')

try {
    while (($n = $fs.Read($buf, 0, $CH)) -gt 0) {
        $part = New-Object byte[] $n
        [Array]::Copy($buf, 0, $part, 0, $n)
        $hash = ($sha.ComputeHash($part) | ForEach-Object { $_.ToString('x2') }) -join ''
        $name = 'part{0:d3}.bin' -f $i
        $path = Join-Path $ChunkDir $name

        $ok = $false
        for ($t = 1; $t -le $Retry -and -not $ok; $t++) {
            try {
                [IO.File]::WriteAllBytes($path, $part)
                if ((Get-Item -LiteralPath $path -ErrorAction Stop).Length -eq $n) {
                    $ok = $true
                } else {
                    Write-Host ("  片 {0} 第 {1} 次：大小不符，重试" -f $i, $t)
                    Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
                    Start-Sleep -Milliseconds 400
                }
            } catch {
                Write-Host ("  片 {0} 第 {1} 次：{2}" -f $i, $t, $_.Exception.Message)
                Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
                Start-Sleep -Milliseconds 400
            }
        }
        if (-not $ok) {
            throw ("分片 {0} 写失败，已中止（重跑本脚本即可，它会先清空分块目录）" -f $i)
        }

        $manifest.Add(('{0},{1},{2}' -f $name, $n, $hash))
        $written += $n
        if ($i % 10 -eq 0) { Write-Host ("  已写 {0} 片 / {1} 字节" -f $i, $written) }
        $i++
    }
} finally {
    $fs.Close()
    $sha.Dispose()
}

# ---------- 分块清单（供本机逐片校验，定位坏片）----------
[IO.File]::WriteAllLines(
    (Join-Path $ChunkDir '_manifest.csv'),
    $manifest,
    (New-Object Text.UTF8Encoding($false))
)

Write-Host ''
Write-Host ("完成：{0} 片，累计 {1} 字节" -f $i, $written)
if ($written -ne $total) {
    Write-Host ("与源文件 {0} 字节不符！" -f $total) -ForegroundColor Red
} else {
    Write-Host "字节数与源文件一致" -ForegroundColor Green
}

$hint = @'

================ 接下来在本机 git bash 里跑 ================
cd /e/日常事务
cat bakchunks/part*.bin > MES26091801/<文件>
stat -c %s MES26091801/<文件>          # 应为 <总字节>
rm -rf bakchunks

# 决定性校验（出「文件 1 上的备份集有效」才算成功）
sqlcmd -S localhost -E -Q "RESTORE VERIFYONLY FROM DISK=N'<本机全路径>\<文件>' WITH CHECKSUM"
===========================================================
'@
Write-Host $hint.Replace('<文件>', $FileName).Replace('<总字节>', "$total").Replace('<本机全路径>', $ClientDir)
