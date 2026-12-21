; NumTag Studio — Inno Setup script
; Сборка установщика: iscc installer.iss (после dotnet publish)
; Требуется Inno Setup 6+: https://jrsoftware.org/isinfo.php

#define MyAppName "NumTag Studio"
#define MyAppNameRu "Номерок Мастер"
#define MyAppVersion "1.0.20"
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
CloseApplications=yes
RestartApplications=no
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
function ExtractUninstallerPath(const UninstallString: String): String;
var
  S: String;
  P: Integer;
begin
  S := Trim(UninstallString);
  if (Length(S) > 0) and (S[1] = '"') then
  begin
    Delete(S, 1, 1);
    P := Pos('"', S);
    if P > 0 then
      Result := Copy(S, 1, P - 1)
    else
      Result := S;
  end
  else
  begin
    P := Pos(' ', S);
    if P > 0 then
      Result := Copy(S, 1, P - 1)
    else
      Result := S;
  end;
end;

function FindPreviousUninstaller(var Uninstaller: String): Boolean;
var
  Key: String;
  Value: String;
begin
  Key := 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{8A4F2C1D-9E3B-4A5F-B7C2-NumTagStudio100}_is1';
  Result := False;

  if RegQueryStringValue(HKLM, Key, 'UninstallString', Value) then
  begin
    Uninstaller := ExtractUninstallerPath(Value);
    Result := FileExists(Uninstaller);
  end;

  if (not Result) and RegQueryStringValue(HKCU, Key, 'UninstallString', Value) then
  begin
    Uninstaller := ExtractUninstallerPath(Value);
    Result := FileExists(Uninstaller);
  end;
end;

function RemovePreviousVersion(): Boolean;
var
  Uninstaller: String;
  ResultCode: Integer;
begin
  Result := True;
  if not FindPreviousUninstaller(Uninstaller) then
    exit;

  if not Exec(Uninstaller, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE,
              ewWaitUntilTerminated, ResultCode) then
  begin
    MsgBox('Не удалось удалить предыдущую версию NumTag Studio.', mbError, MB_OK);
    Result := False;
    exit;
  end;

  if ResultCode <> 0 then
  begin
    MsgBox('Удаление предыдущей версии завершилось с ошибкой. Установка отменена.', mbError, MB_OK);
    Result := False;
  end;
end;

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
  Result := RemovePreviousVersion();
  // .NET 8 Desktop Runtime проверяется при первом запуске;
  // при необходимости добавьте загрузку в [Run] через https://dotnet.microsoft.com/download/dotnet/8.0
end;
