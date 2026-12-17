#define Ver "3.1.0"
#define Product "TodAps Lyrics"
[Setup]
AppId={{4F5FFD4A-D077-4A94-833A-CADAC15D1A5C}
AppName={#Product}
AppVersion={#Ver}
AppPublisher=TodAps
VersionInfoCompany=TodAps
VersionInfoVersion={#Ver}.0
VersionInfoDescription=Instalador de TodAps Lyrics
DefaultDirName={localappdata}\Programs\TodAps Lyrics
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=10.0.19041
DisableProgramGroupPage=yes
DisableDirPage=auto
WizardStyle=modern
SetupIconFile=..\TodapsLyrics.ico
UninstallDisplayIcon={app}\TodapsLyrics.exe
OutputDir=..\instalador
OutputBaseFilename=TodAps-Lyrics-{#Ver}-Windows-x64
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
DisableWelcomePage=no
InfoBeforeFile=Guia.txt
[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
[Messages]
WelcomeLabel1=Te damos la bienvenida a TodAps Lyrics
WelcomeLabel2=Disfruta de letras sincronizadas y fondos animados con los colores de cada álbum.%n%nLa instalación se realiza para tu usuario de Windows. Tus ajustes se conservan al actualizar.
[Tasks]
Name: "desktopicon"; Description: "Crear un acceso directo en el escritorio"; Flags: unchecked
[Files]
Source: "..\dist\TodapsLyrics.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "Guia.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE-*.txt"; DestDir: "{app}\Licencias"; Flags: ignoreversion
Source: "notices\*"; DestDir: "{app}\Licencias"; Flags: ignoreversion
Source: "MicrosoftEdgeWebview2Setup.exe"; Flags: dontcopy
[Icons]
Name: "{userprograms}\TodAps Lyrics"; Filename: "{app}\TodapsLyrics.exe"; WorkingDir: "{app}"
Name: "{userdesktop}\TodAps Lyrics"; Filename: "{app}\TodapsLyrics.exe"; WorkingDir: "{app}"; Tasks: desktopicon
[Run]
Filename: "{app}\TodapsLyrics.exe"; Description: "Abrir TodAps Lyrics"; Flags: nowait postinstall skipifsilent
[Code]
function RuntimeAt(Root: Integer): Boolean;
var V: String;
begin
 Result := RegQueryStringValue(Root, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', V) and (V <> '') and (V <> '0.0.0.0');
end;
function HasRuntime: Boolean;
begin
 Result := RuntimeAt(HKLM32) or RuntimeAt(HKCU);
end;
function PrepareToInstall(var NeedsRestart: Boolean): String;
var Code: Integer;
begin
 Result := '';
 if HasRuntime then exit;
 ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
 if not Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, Code) or not HasRuntime then
   Result := 'Se necesita Microsoft Edge WebView2. Comprueba tu conexión a internet y vuelve a intentarlo.';
end;


