; Instalador do Lume Widget. Para gerar: instalador\gerar.ps1
#ifndef Origem
  #error Use gerar.ps1, que informa a pasta do programa publicado
#endif
#ifdef Teste
  ; Nomes separados para testar sem tocar na instalação de verdade
  #define Nome "Lume Widget Teste"
  #define Exe "LumeWidgetTeste.exe"
  #define Inicio "LumeWidgetTeste"
  #define Id "{{0B5B4C0E-5C1D-4E0B-9C55-7D1B5E1A7E57}"
#else
  #define Nome "Lume Widget"
  #define Exe "LumeWidget.exe"
  #define Inicio "LumeWidget"
  #define Id "{{6E2F7C1A-3B94-4D58-A1C7-52F0D9B8E431}"
#endif
#define Versao GetVersionNumbersString(Origem + "\LumeWidget.exe")
#define ChaveRun "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
AppId={#Id}
AppName={#Nome}
AppVersion={#Versao}
AppVerName={#Nome}
VersionInfoVersion={#Versao}
DefaultDirName={autopf}\{#Nome}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
SetupIconFile=..\lume.ico
UninstallDisplayIcon={app}\{#Exe}
UninstallDisplayName={#Nome}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=no
OutputBaseFilename=Instalar {#Nome}

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktop"; Description: "Criar atalho na Área de Trabalho"
Name: "inicio"; Description: "Abrir junto com o Windows"; Flags: unchecked; Check: not InicioAtivo

[InstallDelete]
; Remove sobras de versões anteriores do programa
Type: files; Name: "{app}\*.dll"

[Files]
Source: "{#Origem}\*"; Excludes: "LumeWidget.exe,*.pdb"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "{#Origem}\LumeWidget.exe"; DestDir: "{app}"; DestName: "{#Exe}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#Nome}"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#Nome}"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"; Tasks: desktop

[Registry]
Root: HKCU; Subkey: "{#ChaveRun}"; ValueType: string; ValueName: "{#Inicio}"; ValueData: """{app}\{#Exe}"""; Tasks: inicio
; Só na remoção: também cobre quem ativou a opção depois, dentro do programa
Root: HKCU; Subkey: "{#ChaveRun}"; ValueType: none; ValueName: "{#Inicio}"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#Exe}"; Description: "Abrir o {#Nome}"; Flags: nowait postinstall skipifsilent
; Atualização pedida dentro do programa: instala sem perguntas e abre de novo
Filename: "{app}\{#Exe}"; Parameters: "--atualizado"; Flags: nowait; Check: Reabrir

[Code]
function InicioAtivo: Boolean;
begin
  Result := RegValueExists(HKCU, '{#ChaveRun}', '{#Inicio}');
end;

function Reabrir: Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:REABRIR|0}') = '1');
end;

procedure FecharPrograma;
var
  Codigo: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM {#Exe}', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
  if Codigo = 0 then Sleep(700);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  FecharPrograma;
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  { Quem já abria com o Windows continua abrindo, agora pela pasta instalada }
  if (CurStep = ssPostInstall) and InicioAtivo then
    RegWriteStringValue(HKCU, '{#ChaveRun}', '{#Inicio}', ExpandConstant('"{app}\{#Exe}"'));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then FecharPrograma;
#ifndef Teste
  if CurUninstallStep = usPostUninstall then
    if SuppressibleMsgBox('Apagar também suas configurações (widgets, atalhos e tema)?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      DeleteFile(ExpandConstant('{%USERPROFILE}\.lume-widget\config.json'));
#endif
end;
