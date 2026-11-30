# Rebuilds the Chinese editor DLL from the original Behavior Designer 1.7.12 package.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $OriginalDll,
    [Parameter(Mandatory)][string] $OutputDll,
    [Parameter(Mandatory)][string] $CecilDll
)

$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $OriginalDll).Path
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDll)
if ($source -eq $destination) { throw 'Use different source and output paths.' }
$catalog = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'zh-CN.json') -Raw -Encoding utf8 | ConvertFrom-Json
if ((Get-FileHash -LiteralPath $source).Hash -ne $catalog.originalSha256) {
    throw 'This patch requires the original Behavior Designer 1.7.12 editor DLL.'
}

Add-Type -Path (Resolve-Path -LiteralPath $CecilDll).Path
$assembly = [Mono.Cecil.AssemblyDefinition]::ReadAssembly($source)
try {
    $module = $assembly.MainModule
    $instructions = @{}
    foreach ($entry in $catalog.strings) {
        if (!$instructions.ContainsKey($entry.token)) {
            $method = [Mono.Cecil.MethodDefinition] $module.LookupToken([int] $entry.token)
            $instructions[$entry.token] = $method.Body.Instructions
        }
        $instruction = $instructions[$entry.token] | Where-Object Offset -eq $entry.offset
        if ($instruction.OpCode.Name -ne 'ldstr' -or $instruction.Operand -cne $entry.from) {
            throw "Unexpected instruction in $($entry.location) at offset $($entry.offset)."
        }
        $instruction.Operand = [string] $entry.to
    }

    foreach ($entry in $catalog.menuItems) {
        $type = $module.GetType("BehaviorDesigner.Editor.$($entry.type)")
        $method = $type.Methods | Where-Object Name -eq $entry.method
        $menu = $method.CustomAttributes | Where-Object AttributeType -like '*UnityEditor.MenuItem'
        if ($menu.ConstructorArguments[0].Value -cne $entry.from) {
            throw "Unexpected menu path on $($type.Name)::$($method.Name)."
        }
        $menu.ConstructorArguments[0] = [Mono.Cecil.CustomAttributeArgument]::new($module.TypeSystem.String, $entry.to)
    }

    # Localize generated captions after BD resolves the task/field name.
    $utility = $module.GetType('BehaviorDesigner.Editor.BehaviorDesignerUtility')
    $attributes = [Mono.Cecil.MethodAttributes]'Assembly, Static, HideBySig'
    $translate = [Mono.Cecil.MethodDefinition]::new('TranslateEditorCaption', $attributes, $module.TypeSystem.String)
    $translate.Parameters.Add([Mono.Cecil.ParameterDefinition]::new($module.TypeSystem.String))
    $utility.Methods.Add($translate)
    $il = $translate.Body.GetILProcessor()
    $equals = [Mono.Cecil.MethodReference]::new('op_Equality', $module.TypeSystem.Boolean, $module.TypeSystem.String)
    $equals.Parameters.Add([Mono.Cecil.ParameterDefinition]::new($module.TypeSystem.String))
    $equals.Parameters.Add([Mono.Cecil.ParameterDefinition]::new($module.TypeSystem.String))
    foreach ($entry in $catalog.captions) {
        $next = $il.Create([Mono.Cecil.Cil.OpCodes]::Nop)
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldstr, [string] $entry.from)
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Call, $equals)
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Brfalse_S, $next)
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldstr, [string] $entry.to)
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
        $il.Append($next)
    }
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)

    $nodeClass = $module.GetType('BehaviorDesigner.Editor.NodeDesigner')
    $nodeName = $nodeClass.Methods | Where-Object Name -eq 'ToString'
    $return = $nodeName.Body.Instructions | Where-Object { $_.OpCode.Name -eq 'ret' }
    $return.OpCode = [Mono.Cecil.Cil.OpCodes]::Call
    $return.Operand = $translate
    $nodeName.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)

    $taskList = $module.GetType('BehaviorDesigner.Editor.TaskList')
    $drawCategory = $taskList.Methods | Where-Object Name -eq 'DrawCategory'
    $taskLabel = $drawCategory.Body.Instructions | Where-Object Offset -eq 0x1fe
    if ($taskLabel.OpCode.Name -ne 'ldloc.s' -or $taskLabel.Operand.Index -ne 4) {
        throw 'Unexpected task list label instructions.'
    }
    $il = $drawCategory.Body.GetILProcessor()
    $il.InsertAfter($taskLabel, $il.Create([Mono.Cecil.Cil.OpCodes]::Call, $translate))

    $searchName = [Mono.Cecil.MethodDefinition]::new('EditorSearchCaption', $attributes, $module.TypeSystem.String)
    $searchName.Parameters.Add([Mono.Cecil.ParameterDefinition]::new($module.TypeSystem.String))
    $utility.Methods.Add($searchName)
    $concat = [Mono.Cecil.MethodReference]::new('Concat', $module.TypeSystem.String, $module.TypeSystem.String)
    foreach ($index in 1..3) { $concat.Parameters.Add([Mono.Cecil.ParameterDefinition]::new($module.TypeSystem.String)) }
    $il = $searchName.Body.GetILProcessor()
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldstr, '/')
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldarg_0)
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Call, $translate)
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Call, $concat)
    $il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)

    foreach ($methodName in 'Search', 'AddTaskTypesToMenu', 'AddCategoryTasksToMenu') {
        $method = $taskList.Methods | Where-Object Name -eq $methodName
        $captionCalls = @($method.Body.Instructions | Where-Object {
            $_.OpCode.Name -eq 'callvirt' -and $_.Operand.Name -eq 'get_Name' -and
            $_.Operand.DeclaringType.Name -eq 'SearchableType'
        })
        if ($captionCalls.Count -eq 0) { throw "Task caption missing from $methodName." }
        $localize = if ($methodName -eq 'Search') { $searchName } else { $translate }
        $il = $method.Body.GetILProcessor()
        foreach ($call in $captionCalls) { $il.InsertAfter($call, $il.Create([Mono.Cecil.Cil.OpCodes]::Call, $localize)) }
    }

    $fieldClass = $module.GetType('BehaviorDesigner.Editor.FieldInspector')
    $drawFields = $fieldClass.Methods | Where-Object { $_.Name -eq 'DrawFields' -and $_.Parameters.Count -eq 3 }
    $labels = @($drawFields.Body.Instructions | Where-Object {
        $_.OpCode.Name -eq 'call' -and $_.Operand.Name -eq 'SplitCamelCase'
    })
    if ($labels.Count -ne 2) { throw 'Unexpected field label instructions.' }
    $il = $drawFields.Body.GetILProcessor()
    foreach ($label in $labels) { $il.InsertAfter($label, $il.Create([Mono.Cecil.Cil.OpCodes]::Call, $translate)) }

    $assembly.Write($destination)
}
finally { $assembly.Dispose() }
