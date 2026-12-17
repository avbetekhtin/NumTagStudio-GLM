; NumTag Studio — Inno Setup script
; Сборка установщика: iscc installer.iss (после dotnet publish)
; Требуется Inno Setup 6+: https://jrsoftware.org/isinfo.php

#define MyAppName "NumTag Studio"
#define MyAppNameRu "Номерок Мастер"
#define MyAppVersion "1.0.3"
#define MyAppPublisher "NumTag Software"
#define MyAppURL "https://numtag.example"
#define MyAppExeName "NumTagStudio.exe"

[Setup]
AppId={{8A4F2C1D-9E3B-4A5F-B7C2-NumTagStudio100}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}/support
DefaultDirName={autopf}\NumTag Studio
DefaultGroupName={#MyAppName}
UninstallDisplayName={#MyAppName} ({#MyAppNameRu})
OutputDir=installer_output
OutputBaseFilename=NumTagStudio-Setup-{#MyAppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
; Подпись кода (указать при релизе):
; SignTool=signtool
LicenseFile=LICENSE.txt

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "quicklaunchicon"; Description: "{cm:CreateQuickLaunchIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Папка publish с файлами приложения (dotnet publish -c Release -r win-x64)
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[Code]
// Проверка версии .NET 8 Desktop Runtime
function IsDotNet8Installed(): Boolean;
var
  runtimeFound: Boolean;
begin
  runtimeFound := RegKeyExists(HKLM, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App\8.0') or
                  RegKeyExists(HKLM, 'SOFTWARE\WOW6432Node\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App\8.0');
  Result := runtimeFound;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  // .NET 8 Desktop Runtime проверяется при первом запуске;
  // при необходимости добавьте загрузку в [Run] через https://dotnet.microsoft.com/download/dotnet/8.0
end;
