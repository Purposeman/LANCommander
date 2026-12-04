<#
    LANCommander Skriptbyggare

    Sätter ihop skript för spel och moddar av moduler: köra ett program eller en .bat, lägga till en
    registerfil eller ett registervärde, packa upp ett arkiv, kopiera filer till en sökväg i Windows. Skriptet växer fram i rutan längst ned
    och klistras in på servern.

    Starta: högerklicka på filen och välj "Kör med PowerShell", eller
        powershell -ExecutionPolicy Bypass -File ScriptBuilder.ps1
#>
param(
    # Laddar bara funktionerna, utan fönster (för test)
    [switch]$NoGui
)

$ModuleTypes = [ordered]@{
    Program       = 'Kör program eller .bat'
    RegFile       = 'Lägg till registerfil (.reg)'
    RegValue      = 'Lägg till registervärde'
    ExtractZip    = 'Packa upp zip i spelmappen'
    ServerArchive = 'Packa upp spel/modd från servern'
    CopyTo        = 'Kopiera fil/mapp till sökväg i Windows'
    CopyFiles     = 'Kopiera filer inom spelmappen'
}

$Platforms = [ordered]@{
    All     = 'Alla plattformar'
    Windows = 'Bara Windows'
    Linux   = 'Bara Linux/SteamOS (Proton)'
}

$ScriptTypes = [ordered]@{
    BeforeStart = 'Before Start (körs före varje start)'
    Install     = 'Install (körs efter installation)'
}

function New-BuilderModule([string]$Type = 'Program', [bool]$Once = $true) {
    [pscustomobject]@{
        Uid         = [guid]::NewGuid().ToString('N').Substring(0, 8)
        Type        = $Type
        Platform    = 'All'
        Once        = $Once
        File        = ''
        Arguments   = ''
        Key         = 'HKEY_CURRENT_USER\Software\'
        Name        = ''
        ValueType   = 'String'
        Value       = ''
        GameId      = ''
        Destination = ''
        Source      = ''
        Target      = '%USERPROFILE%\Documents\'
        ToFolder    = ''
    }
}

# Text i enkla citattecken i PowerShell
function ConvertTo-Quoted([string]$Text) {
    "'" + $Text.Replace("'", "''") + "'"
}

# Sökvägar skrivs med / så att de fungerar på både Windows och Linux
function ConvertTo-PortablePath([string]$Path) {
    $Path.Trim().Trim('"').Replace('\', '/').TrimStart('/')
}

# Delar "/S /D=C:\Spel" eller '"två ord" /q' i argument
function Split-Arguments([string]$Arguments) {
    [regex]::Matches($Arguments, '"[^"]*"|\S+') | ForEach-Object { $_.Value.Trim('"') }
}

function Get-ModuleTitle($Module) {
    switch ($Module.Type) {
        'Program'       { $what = $Module.File }
        'RegFile'       { $what = $Module.File }
        'RegValue'      { $what = (@($Module.Key.TrimEnd('\'), $Module.Name) | Where-Object { $_ }) -join '\' }
        'ExtractZip'    { $what = $Module.File }
        'ServerArchive' { $what = $Module.GameId }
        'CopyTo'        { $what = "$($Module.Source) -> $($Module.Target)" }
        'CopyFiles'     { $what = "$($Module.Source) -> $(if ($Module.ToFolder) { $Module.ToFolder } else { 'spelmappen' })" }
    }

    $title = "$($ModuleTypes[$Module.Type]): $what"

    if ($Module.Platform -ne 'All') { $title += " [$($Module.Platform)]" }
    if ($Module.Once) { $title += ' (en gång)' }

    $title
}

function Get-RegistryFileText($Module) {
    $name = if ([string]::IsNullOrWhiteSpace($Module.Name)) { '@' } else { '"' + $Module.Name.Replace('\', '\\').Replace('"', '\"') + '"' }

    if ($Module.ValueType -eq 'DWORD') {
        $number = 0
        [void][int64]::TryParse($Module.Value.Trim(), [ref]$number)
        $data = 'dword:' + ([uint32]($number -band 0xFFFFFFFF)).ToString('x8')
    }
    else {
        $data = '"' + $Module.Value.Replace('\', '\\').Replace('"', '\"') + '"'
    }

    @(
        'Windows Registry Editor Version 5.00'
        ''
        "[$($Module.Key.Trim().TrimEnd('\'))]"
        "$name=$data"
    ) -join "`r`n"
}

# Sökväg med \ för en .bat, utan citattecken och avslutande \
function ConvertTo-BatchPath([string]$Path) {
    $Path.Trim().Trim('"').Replace('/', '\').TrimEnd('\')
}

# Kopierar %1 (fil eller mapp, relativ till spelmappen) till mappen %2. call låter %2 innehålla
# miljövariabler som %USERPROFILE%. goto i stället för ( ) eftersom sökvägar kan innehålla parenteser.
$CopyToBatch = @(
    '@echo off'
    'set "src=%~dp0..\..\%~1"'
    'if not exist "%src%\*" goto file'
    'call xcopy "%src%\*" "%~2\" /e /i /y /q'
    'goto :eof'
    ':file'
    'call xcopy "%src%" "%~2\" /y /q'
)

# Raderna för en modul, utan plattformsvillkor
function Get-ModuleLines($Module) {
    $once = if ($Module.Once) { ' -Once' } else { '' }
    $done = ConvertTo-Quoted ".lancommander/scriptbuilder/$($Module.Uid).done"
    $destination = ConvertTo-PortablePath $Module.Destination
    $target = if ($destination) { "(Join-Path `$InstallDirectory $(ConvertTo-Quoted $destination))" } else { '$InstallDirectory' }

    switch ($Module.Type) {
        'Program' {
            $line = "Invoke-InPrefix $(ConvertTo-Quoted (ConvertTo-PortablePath $Module.File))"
            $arguments = @(Split-Arguments $Module.Arguments)

            if ($arguments.Count -gt 0) {
                $line += ' -ArgumentList ' + (($arguments | ForEach-Object { ConvertTo-Quoted $_ }) -join ', ')
            }

            "$line$once | Out-Null"
        }
        'RegFile' {
            "Invoke-InPrefix -RegFile $(ConvertTo-Quoted (ConvertTo-PortablePath $Module.File))$once | Out-Null"
        }
        'RegValue' {
            "`$reg = Join-Path `$InstallDirectory $(ConvertTo-Quoted ".lancommander/scriptbuilder/$($Module.Uid).reg")"
            'New-Item -ItemType Directory -Force -Path (Split-Path $reg) | Out-Null'
            'Set-Content -Path $reg -Encoding Unicode -Value @('
            (Get-RegistryFileText $Module) -split "`r`n" | ForEach-Object { "    $(ConvertTo-Quoted $_)" }
            ')'
            "Invoke-InPrefix -RegFile `$reg$once | Out-Null"
        }
        'CopyTo' {
            # Kopieringen görs av en .bat i prefixet, där Windows-sökvägarna finns (prefixet skapas om det saknas).
            # Sökvägarna skickas som argument, så att "en gång" kör om när de ändras.
            $source = ConvertTo-Quoted (ConvertTo-BatchPath $Module.Source).TrimStart('\')
            $target = ConvertTo-Quoted (ConvertTo-BatchPath $Module.Target)

            '$bat = Join-Path $InstallDirectory ''.lancommander/scriptbuilder/copy-to.bat'''
            'New-Item -ItemType Directory -Force -Path (Split-Path $bat) | Out-Null'
            '$lines = @('
            $CopyToBatch | ForEach-Object { "    $(ConvertTo-Quoted $_)" }
            ')'
            '[IO.File]::WriteAllText($bat, ($lines -join "`r`n") + "`r`n")'
            "Invoke-InPrefix `$bat -ArgumentList $source, $target$once | Out-Null"
        }
        { $_ -in 'ExtractZip', 'ServerArchive', 'CopyFiles' } {
            if ($Module.Type -eq 'ExtractZip') {
                $extract = @("Expand-Archive -Path (Join-Path `$InstallDirectory $(ConvertTo-Quoted (ConvertTo-PortablePath $Module.File))) -DestinationPath $target -Force")
            }
            elseif ($Module.Type -eq 'ServerArchive') {
                $extract = @("Expand-LatestArchive -GameId $(ConvertTo-Quoted $Module.GameId.Trim()) -DestinationPath $target | Out-Null")
            }
            else {
                # En mapp kopieras med sitt innehåll, en fil eller ett mönster som *.dll som den är
                $toFolder = ConvertTo-PortablePath $Module.ToFolder
                $to = if ($toFolder) { "(Join-Path `$InstallDirectory $(ConvertTo-Quoted $toFolder))" } else { '$InstallDirectory' }

                $extract = @(
                    "`$from = Join-Path `$InstallDirectory $(ConvertTo-Quoted (ConvertTo-PortablePath $Module.Source))"
                    "`$to = $to"
                    'New-Item -ItemType Directory -Force -Path $to | Out-Null'
                    'if (Test-Path -LiteralPath $from -PathType Container) { $from = Join-Path $from ''*'' }'
                    'Copy-Item -Path $from -Destination $to -Recurse -Force'
                )
            }

            if ($Module.Once) {
                "`$done = Join-Path `$InstallDirectory $done"
                'if (-not (Test-Path $done)) {'
                $extract | ForEach-Object { "    $_" }
                '    New-Item -ItemType File -Force -Path $done | Out-Null'
                '}'
            }
            else {
                $extract
            }
        }
    }
}

function Get-ScriptText($Modules, [string]$ScriptType) {
    $json = ConvertTo-Json -InputObject @($Modules) -Depth 4 -Compress
    $state = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($json))

    $lines = @(
        "# Skapat med LANCommander Skriptbyggare ($ScriptType). Ändra det helst i byggaren: kopiera hela skriptet och välj ""Läs in""."
        "# ScriptBuilder: $state"
    )

    $number = 0

    foreach ($module in $Modules) {
        $number++
        $lines += ''
        $lines += "# $number. $(Get-ModuleTitle $module)"

        $body = @(Get-ModuleLines $module)

        switch ($module.Platform) {
            'Windows' { $lines += 'if ($IsWindows) {'; $lines += $body | ForEach-Object { "    $_" }; $lines += '}' }
            'Linux'   { $lines += 'if (-not $IsWindows) {'; $lines += $body | ForEach-Object { "    $_" }; $lines += '}' }
            default   { $lines += $body }
        }
    }

    $lines -join "`r`n"
}

# Läser modulerna ur ett skript som byggaren har skapat
function Read-BuilderScript([string]$Text) {
    $match = [regex]::Match($Text, '# ScriptBuilder: (\S+)')

    if (-not $match.Success) { return $null }

    $json = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($match.Groups[1].Value))
    $modules = @()

    foreach ($item in @(ConvertFrom-Json $json)) {
        $module = New-BuilderModule

        foreach ($property in $item.PSObject.Properties) {
            if ($module.PSObject.Properties[$property.Name]) {
                $module.($property.Name) = $property.Value
            }
        }

        $modules += $module
    }

    $scriptType = if ($Text -match '^# Skapat med LANCommander Skriptbyggare \((\w+)\)') { $Matches[1] } else { 'BeforeStart' }

    @{ Modules = $modules; ScriptType = $scriptType }
}

if ($NoGui) { return }

Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
[System.Windows.Forms.Application]::EnableVisualStyles()

$script:modules = New-Object System.Collections.ArrayList
$script:loading = $false

$form = New-Object System.Windows.Forms.Form
$form.Text = 'LANCommander Skriptbyggare'
$form.Size = New-Object System.Drawing.Size(1050, 820)
$form.MinimumSize = New-Object System.Drawing.Size(900, 650)
$form.StartPosition = 'CenterScreen'
$form.Font = New-Object System.Drawing.Font('Segoe UI', 9)

function Add-Control($Parent, $Control, $X, $Y, $Width, $Height, $Anchor = 'Top, Left') {
    $Control.Location = New-Object System.Drawing.Point($X, $Y)
    $Control.Size = New-Object System.Drawing.Size($Width, $Height)
    $Control.Anchor = $Anchor
    $Parent.Controls.Add($Control)
    $Control
}

function New-Label($Text) {
    $label = New-Object System.Windows.Forms.Label
    $label.Text = $Text
    $label
}

function New-ComboBox($Items) {
    $combo = New-Object System.Windows.Forms.ComboBox
    $combo.DropDownStyle = 'DropDownList'
    foreach ($item in $Items.Values) { [void]$combo.Items.Add($item) }
    $combo
}

function Get-Key($Items, $Text) {
    foreach ($key in $Items.Keys) { if ($Items[$key] -eq $Text) { return $key } }
}

# Skripttyp
Add-Control $form (New-Label 'Skripttyp:') 12 15 80 20 | Out-Null
$scriptTypeBox = Add-Control $form (New-ComboBox $ScriptTypes) 95 12 260 24
$scriptTypeBox.SelectedIndex = 0

$help = Add-Control $form (New-Label '') 370 8 650 40 'Top, Left, Right'
$help.Text = "Klistra in skriptet på servern under spelets (eller moddens) Scripts med samma typ. Moddar körs i huvudspelets prefix. " +
    "Sökvägar är relativa till spelmappen. ""En gång"" kör om när kommandot ändras eller prefixet skapas på nytt."

# Modullista
$list = Add-Control $form (New-Object System.Windows.Forms.ListBox) 12 55 420 330 'Top, Left'
$list.HorizontalScrollbar = $true

$addButton = Add-Control $form (New-Object System.Windows.Forms.Button) 12 390 100 28
$addButton.Text = 'Lägg till'
$removeButton = Add-Control $form (New-Object System.Windows.Forms.Button) 118 390 100 28
$removeButton.Text = 'Ta bort'
$upButton = Add-Control $form (New-Object System.Windows.Forms.Button) 224 390 100 28
$upButton.Text = 'Flytta upp'
$downButton = Add-Control $form (New-Object System.Windows.Forms.Button) 330 390 100 28
$downButton.Text = 'Flytta ned'

# Modulredigerare
$editor = Add-Control $form (New-Object System.Windows.Forms.GroupBox) 445 50 580 370 'Top, Left, Right'
$editor.Text = 'Modul'

Add-Control $editor (New-Label 'Typ:') 12 28 130 20 | Out-Null
$typeBox = Add-Control $editor (New-ComboBox $ModuleTypes) 150 25 260 24
Add-Control $editor (New-Label 'Plattform:') 12 60 130 20 | Out-Null
$platformBox = Add-Control $editor (New-ComboBox $Platforms) 150 57 260 24
$onceBox = Add-Control $editor (New-Object System.Windows.Forms.CheckBox) 150 88 400 22
$onceBox.Text = 'Kör bara en gång (hoppa över om det redan har körts)'

# Fält som visas beroende på typ: namn, etikett, vilka typer
$fieldSpecs = @(
    @{ Name = 'File';        Label = 'Fil:';               Types = 'Program', 'RegFile', 'ExtractZip' }
    @{ Name = 'Arguments';   Label = 'Argument:';          Types = 'Program' }
    @{ Name = 'Key';         Label = 'Registernyckel:';    Types = 'RegValue' }
    @{ Name = 'Name';        Label = 'Värdenamn:';         Types = 'RegValue' }
    @{ Name = 'ValueType';   Label = 'Värdetyp:';          Types = 'RegValue' }
    @{ Name = 'Value';       Label = 'Värde:';             Types = 'RegValue' }
    @{ Name = 'GameId';      Label = 'ID på servern:';     Types = 'ServerArchive' }
    @{ Name = 'Destination'; Label = 'Packa upp till:';    Types = 'ExtractZip', 'ServerArchive' }
    @{ Name = 'Source';      Label = 'Fil eller mapp:';    Types = 'CopyTo', 'CopyFiles' }
    @{ Name = 'Target';      Label = 'Till mappen:';       Types = 'CopyTo' }
    @{ Name = 'ToFolder';    Label = 'Till mappen:';       Types = 'CopyFiles' }
)

$fields = @{}
$y = 122

foreach ($spec in $fieldSpecs) {
    $label = Add-Control $editor (New-Label $spec.Label) 12 ($y + 3) 130 20

    if ($spec.Name -eq 'ValueType') {
        $box = Add-Control $editor (New-ComboBox ([ordered]@{ String = 'String'; DWORD = 'DWORD' })) 150 $y 160 24
    }
    else {
        $box = Add-Control $editor (New-Object System.Windows.Forms.TextBox) 150 $y 415 24 'Top, Left, Right'
    }

    $fields[$spec.Name] = @{ Label = $label; Input = $box; Types = $spec.Types }
    $y += 30
}

$typeHelp = Add-Control $editor (New-Label '') 12 248 555 110 'Top, Left, Right'
$typeHelp.ForeColor = [System.Drawing.Color]::DimGray

$typeHelps = @{
    Program       = "Kör en .exe eller .bat i spelmappen, t.ex. codec\setup.exe med argumentet /S. På Linux körs den i spelets Proton-prefix."
    RegFile       = "Importerar en .reg-fil som finns i spelmappen, t.ex. settings.reg. På Linux hamnar den i spelets prefix."
    RegValue      = "Skriver ett värde i registret. Nyckeln börjar med HKEY_CURRENT_USER\ eller HKEY_LOCAL_MACHINE\. Tomt värdenamn = standardvärdet. DWORD skrivs som ett tal. HKEY_LOCAL_MACHINE kräver administratör på Windows."
    ExtractZip    = "Packar upp en .zip som finns i spelmappen, t.ex. pod-proton.zip. Tomt ""Packa upp till"" = spelmappen. Befintliga filer skrivs över."
    ServerArchive = "Hämtar och packar upp senaste arkivet för ett spel eller en modd på servern. ID:t är GUID:en i adressen när du öppnar den på servern."
    CopyTo        = "Kopierar en fil eller innehållet i en mapp i spelmappen (t.ex. mydocs från modden) till en mapp i Windows, t.ex. %USERPROFILE%\Documents\My Games\XIII, %APPDATA%\Spel eller %SystemRoot%\SysWOW64. På Linux hamnar det i spelets prefix, som skapas om det saknas. Befintliga filer skrivs över: låt ""en gång"" vara ikryssat om spelet sparar där. Mappar under C:\Windows och Program Files kräver administratör på Windows. Undvik å, ä och ö."
    CopyFiles     = "Kopierar filer från en mapp i spelmappen till en annan, t.ex. indeo/IR41_32.DLL eller indeo/*.dll till system. En mapp kopieras med allt innehåll. Tomt ""Till mappen"" = spelmappen, som skapas om den saknas. Befintliga filer skrivs över. På Linux måste stora och små bokstäver stämma med filerna."
}

# Skriptet
Add-Control $form (New-Label 'Skript:') 12 432 200 20 'Top, Left' | Out-Null
$preview = Add-Control $form (New-Object System.Windows.Forms.TextBox) 12 455 1010 270 'Top, Bottom, Left, Right'
$preview.Multiline = $true
$preview.ReadOnly = $true
$preview.ScrollBars = 'Both'
$preview.WordWrap = $false
$preview.Font = New-Object System.Drawing.Font('Consolas', 10)
$preview.BackColor = [System.Drawing.Color]::White

$copyButton = Add-Control $form (New-Object System.Windows.Forms.Button) 12 735 140 30 'Bottom, Left'
$copyButton.Text = 'Kopiera skript'
$loadButton = Add-Control $form (New-Object System.Windows.Forms.Button) 160 735 200 30 'Bottom, Left'
$loadButton.Text = 'Läs in skript från urklipp'
$saveButton = Add-Control $form (New-Object System.Windows.Forms.Button) 368 735 140 30 'Bottom, Left'
$saveButton.Text = 'Spara som .ps1'
$status = Add-Control $form (New-Label '') 520 742 500 20 'Bottom, Left, Right'

function Get-SelectedModule {
    if ($list.SelectedIndex -ge 0) { $script:modules[$list.SelectedIndex] }
}

function Update-Preview {
    $scriptType = Get-Key $ScriptTypes $scriptTypeBox.SelectedItem
    $preview.Text = Get-ScriptText $script:modules $scriptType
}

function Update-List {
    $selected = $list.SelectedIndex
    $script:loading = $true
    $list.BeginUpdate()
    $list.Items.Clear()

    $number = 0
    foreach ($module in $script:modules) {
        $number++
        [void]$list.Items.Add("$number. $(Get-ModuleTitle $module)")
    }

    $list.EndUpdate()

    if ($selected -ge $list.Items.Count) { $selected = $list.Items.Count - 1 }
    $list.SelectedIndex = $selected
    $script:loading = $false
}

function Update-Fields {
    $module = Get-SelectedModule
    $editor.Enabled = $null -ne $module

    $script:loading = $true

    if ($module) {
        $typeBox.SelectedItem = $ModuleTypes[$module.Type]
        $platformBox.SelectedItem = $Platforms[$module.Platform]
        $onceBox.Checked = [bool]$module.Once

        $y = 122

        foreach ($spec in $fieldSpecs) {
            $name = $spec.Name
            $field = $fields[$name]
            $visible = $field.Types -contains $module.Type
            $field.Label.Visible = $visible
            $field.Input.Visible = $visible

            # Bara synliga fält tar plats
            if ($visible) {
                $field.Label.Top = $y + 3
                $field.Input.Top = $y
                $y += 30
            }

            if ($name -eq 'ValueType') { $field.Input.SelectedItem = $module.ValueType }
            else { $field.Input.Text = $module.$name }
        }

        $typeHelp.Top = $y + 6
        $typeHelp.Text = $typeHelps[$module.Type]
    }

    $script:loading = $false
}

function Save-Fields {
    if ($script:loading) { return }

    $module = Get-SelectedModule
    if (-not $module) { return }

    $type = Get-Key $ModuleTypes $typeBox.SelectedItem
    $typeChanged = $type -ne $module.Type

    $module.Type = $type
    $module.Platform = Get-Key $Platforms $platformBox.SelectedItem
    $module.Once = $onceBox.Checked

    foreach ($name in $fields.Keys) {
        if ($name -eq 'ValueType') { $module.ValueType = [string]$fields[$name].Input.SelectedItem }
        else { $module.$name = $fields[$name].Input.Text }
    }

    $index = $list.SelectedIndex
    $script:loading = $true
    $list.Items[$index] = "$($index + 1). $(Get-ModuleTitle $module)"
    $script:loading = $false

    if ($typeChanged) { Update-Fields }

    Update-Preview
}

$list.add_SelectedIndexChanged({ if (-not $script:loading) { Update-Fields } })
$typeBox.add_SelectedIndexChanged({ Save-Fields })
$platformBox.add_SelectedIndexChanged({ Save-Fields })
$onceBox.add_CheckedChanged({ Save-Fields })

foreach ($field in $fields.Values) {
    if ($field.Input -is [System.Windows.Forms.ComboBox]) { $field.Input.add_SelectedIndexChanged({ Save-Fields }) }
    else { $field.Input.add_TextChanged({ Save-Fields }) }
}

$scriptTypeBox.add_SelectedIndexChanged({ Update-Preview })

$addButton.add_Click({
    $once = (Get-Key $ScriptTypes $scriptTypeBox.SelectedItem) -eq 'BeforeStart'
    [void]$script:modules.Add((New-BuilderModule -Once $once))
    Update-List
    $list.SelectedIndex = $script:modules.Count - 1
    Update-Preview
})

$removeButton.add_Click({
    if ($list.SelectedIndex -lt 0) { return }
    $script:modules.RemoveAt($list.SelectedIndex)
    Update-List
    Update-Fields
    Update-Preview
})

function Move-Selected([int]$Offset) {
    $index = $list.SelectedIndex
    $newIndex = $index + $Offset
    if ($index -lt 0 -or $newIndex -lt 0 -or $newIndex -ge $script:modules.Count) { return }

    $module = $script:modules[$index]
    $script:modules.RemoveAt($index)
    $script:modules.Insert($newIndex, $module)
    Update-List
    $list.SelectedIndex = $newIndex
    Update-Preview
}

$upButton.add_Click({ Move-Selected -1 })
$downButton.add_Click({ Move-Selected 1 })

$copyButton.add_Click({
    if ($preview.Text) {
        [System.Windows.Forms.Clipboard]::SetText($preview.Text)
        $status.Text = 'Skriptet är kopierat.'
    }
})

$loadButton.add_Click({
    $loaded = Read-BuilderScript ([System.Windows.Forms.Clipboard]::GetText())

    if (-not $loaded) {
        $status.Text = 'Urklippet innehåller inget skript från byggaren.'
        return
    }

    $script:modules.Clear()
    foreach ($module in $loaded.Modules) { [void]$script:modules.Add($module) }

    if ($ScriptTypes.Contains($loaded.ScriptType)) { $scriptTypeBox.SelectedItem = $ScriptTypes[$loaded.ScriptType] }

    Update-List
    if ($script:modules.Count -gt 0) { $list.SelectedIndex = 0 }
    Update-Fields
    Update-Preview
    $status.Text = "Läste in $($script:modules.Count) moduler."
})

$saveButton.add_Click({
    $dialog = New-Object System.Windows.Forms.SaveFileDialog
    $dialog.Filter = 'PowerShell-skript (*.ps1)|*.ps1'
    $dialog.FileName = 'BeforeStart.ps1'

    if ($dialog.ShowDialog() -eq 'OK') {
        [IO.File]::WriteAllText($dialog.FileName, $preview.Text, (New-Object System.Text.UTF8Encoding($true)))
        $status.Text = "Sparat: $($dialog.FileName)"
    }
})

Update-Fields
Update-Preview
[void]$form.ShowDialog()
