param(
  [string]$Assembly,
  [string]$Filter = '.*',
  [string]$Dir = "C:\Program Files\N.I.N.A. - Nighttime Imaging 'N' Astronomy",
  [switch]$Members,
  [switch]$Attributes
)
$script:dir = $Dir
$onResolve = [System.ResolveEventHandler] {
  param($s, $e)
  $n = ($e.Name.Split(','))[0]
  $p = Join-Path $script:dir ($n + ".dll")
  if (Test-Path $p) { return [System.Reflection.Assembly]::LoadFrom($p) }
  return $null
}
[System.AppDomain]::CurrentDomain.add_AssemblyResolve($onResolve)
$a = [System.Reflection.Assembly]::LoadFrom($Assembly)
"ASSEMBLY: $($a.FullName)"
$BF = [System.Reflection.BindingFlags]::Public -bor [System.Reflection.BindingFlags]::NonPublic -bor `
      [System.Reflection.BindingFlags]::Instance -bor [System.Reflection.BindingFlags]::Static -bor `
      [System.Reflection.BindingFlags]::DeclaredOnly
$types = $a.GetTypes() | Where-Object { $_.FullName -match $Filter } | Sort-Object FullName
foreach ($t in $types) {
  $kind = if ($t.IsInterface) { 'interface' } elseif ($t.IsEnum) { 'enum' } elseif ($t.IsAbstract) { 'abstract class' } else { 'class' }
  ""
  "=== $kind $($t.FullName)  BASE: $($t.BaseType) ==="
  if ($Attributes) {
    foreach ($ca in $t.GetCustomAttributesData()) { "  [attr] $($ca.AttributeType.FullName)" }
  }
  if ($Members) {
    foreach ($m in $t.GetMembers($BF)) {
      switch ($m.MemberType) {
        'Property' {
          $p = [System.Reflection.PropertyInfo]$m
          $g = $p.GetGetMethod($true); $s = $p.GetSetMethod($true)
          $acc = ''
          if ($g) { $acc += 'get; ' }
          if ($s) { $acc += 'set; ' }
          "  prop $($p.PropertyType.Name) $($p.Name) { $acc}"
        }
        'Method' {
          $mi = [System.Reflection.MethodInfo]$m
          $ps = ($mi.GetParameters() | ForEach-Object { $_.ParameterType.Name + ' ' + $_.Name }) -join ', '
          $pre = if ($mi.IsStatic) { 'static' } else { 'inst' }
          "  $pre $($mi.ReturnType.Name) $($mi.Name)($ps)"
        }
        'Event' {
          "  event $((($m -as [System.Reflection.EventInfo]).EventHandlerType).Name) $($m.Name)"
        }
        'Constructor' {
          $ps = (($m -as [System.Reflection.ConstructorInfo]).GetParameters() | ForEach-Object { $_.ParameterType.Name + ' ' + $_.Name }) -join ', '
          "  ctor($ps)"
        }
        'Field' {
          "  field $((($m -as [System.Reflection.FieldInfo]).FieldType).Name) $($m.Name)"
        }
        default { "  $($m.MemberType) $($m.Name)" }
      }
    }
  }
}
