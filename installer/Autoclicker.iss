#ifndef AppSourceDir
  #error AppSourceDir must point to the self-contained Windows x64 publish directory.
#endif
#ifndef PackageOutputDir
  #error PackageOutputDir must point to the release output directory.
#endif
#ifndef AppVersion
  #error AppVersion must match the published executable.
#endif

[Setup]
AppId={{07A17CCB-5C4E-42C5-8FE0-8A56286ABC73}
AppName=Autoclicker
AppVersion={#AppVersion}
AppPublisher=Chillnight
AppPublisherURL=https://github.com/Chillnight/Autoclicker
AppUpdatesURL=https://github.com/Chillnight/Autoclicker/releases/latest
AppSupportURL=https://github.com/Chillnight/Autoclicker/issues
DefaultDirName={localappdata}\Programs\Autoclicker
DefaultGroupName=Autoclicker
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=lowest
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
CloseApplicationsFilter=Autoclicker.exe
RestartApplications=no
SetupIconFile=..\src\Autoclicker\Autoclicker.ico
UninstallDisplayIcon={app}\Autoclicker.exe
OutputDir={#PackageOutputDir}
OutputBaseFilename=Autoclicker-Setup-{#AppVersion}-win-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern dynamic zircon hidebevels
VersionInfoVersion={#AppVersion}
VersionInfoProductVersion={#AppVersion}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoProductName=Autoclicker
VersionInfoDescription=Autoclicker Setup
VersionInfoOriginalFileName=Autoclicker-Setup-{#AppVersion}-win-x64.exe

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
WelcomeLabel1=Set up Autoclicker
WelcomeLabel2=Autoclicker repeats mouse clicks or a key press at the interval you choose.%n%nSetup installs it for your Windows account and adds a Start menu shortcut. Your settings stay on this PC.

[Tasks]
Name: "desktopicon"; Description: "Add a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#AppSourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Autoclicker"; Filename: "{app}\Autoclicker.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\Autoclicker"; Filename: "{app}\Autoclicker.exe"; WorkingDir: "{app}"; Tasks: desktopicon
