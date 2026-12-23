# Gera o icon.ico (velocímetro) em vários tamanhos.
Add-Type -AssemblyName System.Drawing
$sizes = 16,20,24,32,48,64,256
$pngs = foreach ($s in $sizes) {
  $b = New-Object Drawing.Bitmap $s,$s
  $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'
  $r = New-Object Drawing.RectangleF 0,0,$s,$s
  $br = New-Object Drawing.Drawing2D.LinearGradientBrush $r,([Drawing.Color]::FromArgb(255,40,150,240)),([Drawing.Color]::FromArgb(255,0,84,180)),90
  $d = $s*0.44; $m = $s-$d-0.5
  $p = New-Object Drawing.Drawing2D.GraphicsPath
  $p.AddArc(0,0,$d,$d,180,90); $p.AddArc($m,0,$d,$d,270,90); $p.AddArc($m,$m,$d,$d,0,90); $p.AddArc(0,$m,$d,$d,90,90); $p.CloseFigure()
  $g.FillPath($br,$p)
  $pen = New-Object Drawing.Pen ([Drawing.Color]::White),([single]($s*0.11)); $pen.StartCap='Round'; $pen.EndCap='Round'
  $g.DrawArc($pen,[single]($s*0.2),[single]($s*0.24),[single]($s*0.6),[single]($s*0.6),160,220)
  $g.DrawLine($pen,[single]($s*0.5),[single]($s*0.58),[single]($s*0.63),[single]($s*0.42))
  $ms = New-Object IO.MemoryStream; $b.Save($ms,'Png'); ,$ms.ToArray()
}
$out = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$off = 6 + 16*$sizes.Count
for ($i=0; $i -lt $sizes.Count; $i++) {
  $n = [byte]($sizes[$i] % 256)
  $w.Write($n); $w.Write($n); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32)
  $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$off); $off += $pngs[$i].Length
}
foreach ($x in $pngs) { $w.Write([byte[]]$x) }
[IO.File]::WriteAllBytes("$PSScriptRoot\icon.ico", $out.ToArray())
