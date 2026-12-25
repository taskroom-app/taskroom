; Installer for TaskRoom Free. Needs Inno Setup 6.3 or later. Built by build.ps1, which passes the values below.
; Installs for the current user only and never asks for administrator rights.
; This file is UTF-8.

#ifndef AppVersion
  #error Run build.ps1 instead of compiling this file directly
#endif
#ifndef SourceDir
  #error SourceDir is missing
#endif
#ifndef OutputDir
  #error OutputDir is missing
#endif
#ifndef IconFile
  #error IconFile is missing
#endif

#define AppName "TaskRoom Free"
#define AppExe "TaskRoomFree.exe"
#define HomePage "https://github.com/taskroom-app/taskroom"
; Not every version of Inno Setup comes with every language.
#define HasLanguage(str File) FileExists(AddBackslash(CompilerPath) + "Languages\" + File)

[Setup]
; Never change the AppId: it is how a new version finds the installed one.
AppId={{948DA7BB-E87A-44D6-971A-6FAD5A94EAC3}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Henri Wang
AppCopyright=Copyright (C) 2026 Henri Wang
AppPublisherURL={#HomePage}
AppSupportURL={#HomePage}/issues
AppUpdatesURL={#HomePage}/releases/latest
AppContact=taskroomapp@outlook.com
VersionInfoVersion={#AppVersion}
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#AppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
ArchitecturesInstallIn64BitMode=x64compatible
; The app is asked to exit in [Code]. Windows must not close it, and nothing may ever end it by force.
CloseApplications=no
RestartApplications=no
SetupMutex=TaskRoomFreeSetup
OutputDir={#OutputDir}
OutputBaseFilename=TaskRoom-Free-Setup-{#AppVersion}-x64
SetupIconFile={#IconFile}
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
ShowLanguageDialog=auto
Compression=lzma2/max
SolidCompression=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
#if HasLanguage("Korean.isl")
Name: "ko"; MessagesFile: "compiler:Languages\Korean.isl"
#endif
#if HasLanguage("Thai.isl")
Name: "th"; MessagesFile: "compiler:Languages\Thai.isl"
#endif
#if HasLanguage("ChineseSimplified.isl")
Name: "zh"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
#endif

[CustomMessages]
en.NeedsWindows=TaskRoom Free needs Windows 11 version 24H2 or later (build 26100). This computer has build %1.%n%nNothing was installed.
en.NeedsX64=TaskRoom Free needs Windows on a 64-bit Intel or AMD processor (x64). This computer has a different kind of processor.%n%nNothing was installed.
en.StillRunning=TaskRoom Free is still running. Right-click its icon at the right end of the taskbar, choose Exit, and try again.%n%nIt is not closed by force, because it first has to put your windows back and turn the sound of muted programs on again.
en.DeleteData=Do you also want to delete your TaskRoom Free settings and notes?%n%n%1%n%nChoose No if you may install it again. Your Windows desktops and windows stay as they are either way.

ja.NeedsWindows=TaskRoom Free には Windows 11 バージョン 24H2 以降（ビルド 26100 以降）が必要です。このパソコンはビルド %1 です。%n%nインストールは行われていません。
ja.NeedsX64=TaskRoom Free には 64 ビットの Intel または AMD プロセッサ（x64）の Windows が必要です。このパソコンのプロセッサは対応していません。%n%nインストールは行われていません。
ja.StillRunning=TaskRoom Free がまだ動いています。タスクバー右端のアイコンを右クリックして「終了」を選び、もう一度お試しください。%n%nしまったウィンドウを元に戻し、消した音を戻してから終わる必要があるため、強制終了はしません。
ja.DeleteData=TaskRoom Free の設定とメモも削除しますか？%n%n%1%n%nまたインストールするかもしれない場合は「いいえ」を選んでください。どちらを選んでも、Windows のデスクトップとウィンドウはそのまま残ります。

de.NeedsWindows=TaskRoom Free benötigt Windows 11 Version 24H2 oder neuer (Build 26100). Auf diesem Computer läuft Build %1.%n%nEs wurde nichts installiert.
de.NeedsX64=TaskRoom Free benötigt Windows auf einem 64-Bit-Prozessor von Intel oder AMD (x64). Dieser Computer hat einen anderen Prozessortyp.%n%nEs wurde nichts installiert.
de.StillRunning=TaskRoom Free läuft noch. Klicken Sie mit der rechten Maustaste auf das Symbol rechts in der Taskleiste, wählen Sie „Exit“ und versuchen Sie es erneut.%n%nDas Programm wird nicht zwangsweise beendet, weil es zuerst Ihre Fenster zurückholen und stummgeschaltete Programme wieder laut schalten muss.
de.DeleteData=Möchten Sie auch Ihre Einstellungen und Notizen von TaskRoom Free löschen?%n%n%1%n%nWählen Sie „Nein“, wenn Sie das Programm vielleicht wieder installieren. Ihre Windows-Desktops und Fenster bleiben in jedem Fall unverändert.

fr.NeedsWindows=TaskRoom Free nécessite Windows 11 version 24H2 ou ultérieure (build 26100). Cet ordinateur utilise la build %1.%n%nRien n’a été installé.
fr.NeedsX64=TaskRoom Free nécessite Windows sur un processeur Intel ou AMD 64 bits (x64). Cet ordinateur a un autre type de processeur.%n%nRien n’a été installé.
fr.StillRunning=TaskRoom Free est encore en cours d’exécution. Faites un clic droit sur son icône à droite de la barre des tâches, choisissez « Exit », puis réessayez.%n%nL’application n’est pas fermée de force, car elle doit d’abord remettre vos fenêtres en place et rétablir le son des programmes coupés.
fr.DeleteData=Voulez-vous aussi supprimer vos réglages et vos notes de TaskRoom Free ?%n%n%1%n%nChoisissez Non si vous pensez le réinstaller. Dans tous les cas, vos bureaux Windows et vos fenêtres restent tels quels.

es.NeedsWindows=TaskRoom Free necesita Windows 11 versión 24H2 o posterior (compilación 26100). Este equipo tiene la compilación %1.%n%nNo se ha instalado nada.
es.NeedsX64=TaskRoom Free necesita Windows en un procesador Intel o AMD de 64 bits (x64). Este equipo tiene otro tipo de procesador.%n%nNo se ha instalado nada.
es.StillRunning=TaskRoom Free sigue abierto. Haga clic con el botón derecho en su icono, a la derecha de la barra de tareas, elija «Exit» e inténtelo de nuevo.%n%nNo se cierra a la fuerza, porque antes tiene que devolver las ventanas a su sitio y reactivar el sonido de los programas silenciados.
es.DeleteData=¿Quiere eliminar también los ajustes y las notas de TaskRoom Free?%n%n%1%n%nElija No si es posible que lo instale de nuevo. En cualquier caso, sus escritorios de Windows y sus ventanas no cambian.

#if HasLanguage("Korean.isl")
ko.NeedsWindows=TaskRoom Free에는 Windows 11 버전 24H2 이상(빌드 26100 이상)이 필요합니다. 이 컴퓨터는 빌드 %1입니다.%n%n아무것도 설치하지 않았습니다.
ko.NeedsX64=TaskRoom Free에는 64비트 Intel 또는 AMD 프로세서(x64)용 Windows가 필요합니다. 이 컴퓨터의 프로세서는 지원하지 않습니다.%n%n아무것도 설치하지 않았습니다.
ko.StillRunning=TaskRoom Free가 아직 실행 중입니다. 작업 표시줄 오른쪽 끝의 아이콘을 마우스 오른쪽 단추로 클릭하고 ‘종료’를 선택한 다음 다시 시도하세요.%n%n치워 둔 창을 되돌리고 끈 소리를 다시 켠 뒤에 끝나야 하므로 강제로 종료하지 않습니다.
ko.DeleteData=TaskRoom Free의 설정과 메모도 삭제할까요?%n%n%1%n%n다시 설치할 수도 있다면 ‘아니요’를 선택하세요. 어느 쪽을 선택해도 Windows 데스크톱과 창은 그대로 남습니다.
#endif

#if HasLanguage("Thai.isl")
th.NeedsWindows=TaskRoom Free ต้องใช้ Windows 11 เวอร์ชัน 24H2 ขึ้นไป (บิลด์ 26100) คอมพิวเตอร์นี้เป็นบิลด์ %1%n%nยังไม่ได้ติดตั้งอะไร
th.NeedsX64=TaskRoom Free ต้องใช้ Windows บนโปรเซสเซอร์ Intel หรือ AMD แบบ 64 บิต (x64) คอมพิวเตอร์นี้ใช้โปรเซสเซอร์ชนิดอื่น%n%nยังไม่ได้ติดตั้งอะไร
th.StillRunning=TaskRoom Free ยังทำงานอยู่ คลิกขวาที่ไอคอนทางขวาสุดของแถบงาน เลือก “ออก” แล้วลองอีกครั้ง%n%nเราไม่บังคับปิด เพราะโปรแกรมต้องนำหน้าต่างที่เก็บไว้กลับมาและเปิดเสียงที่ปิดไว้ก่อน
th.DeleteData=ต้องการลบการตั้งค่าและโน้ตของ TaskRoom Free ด้วยหรือไม่%n%n%1%n%nเลือก “ไม่” ถ้าอาจติดตั้งอีก ไม่ว่าเลือกแบบไหน เดสก์ท็อปและหน้าต่างของ Windows จะยังเหมือนเดิม
#endif

#if HasLanguage("ChineseSimplified.isl")
zh.NeedsWindows=TaskRoom Free 需要 Windows 11 24H2 或更新的版本（内部版本 26100 起）。这台电脑是 %1。%n%n什么都没有安装。
zh.NeedsX64=TaskRoom Free 需要 64 位 Intel 或 AMD 处理器（x64）上的 Windows，这台电脑的处理器不是这一种。%n%n什么都没有安装。
zh.StillRunning=TaskRoom Free 还在运行。右键点任务栏最右边它的图标，选「退出」，再试一次。%n%n安装程序不会强行结束它，因为它要先把收起的窗口放回来，把静音的程序恢复声音。
zh.DeleteData=要不要把 TaskRoom Free 的设置和便签也删掉？%n%n%1%n%n以后可能再装的话，选「否」。不管选哪个，Windows 的桌面和窗口都不会变。
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; A silent update starts the app again if it was running before.
Filename: "{app}\{#AppExe}"; Parameters: "--resume"; Flags: nowait skipifnotsilent; Check: WasRunningBefore

[Code]
const
  OldestBuild = 26100; { Windows 11 24H2 }
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ApprovedKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';
  RunValue = '{#AppName}';

var
  WasRunning: Boolean;

function InitializeSetup: Boolean;
var
  Version: TWindowsVersion;
begin
  Result := False;
  GetWindowsVersionEx(Version);
  if ProcessorArchitecture <> paX64 then
    SuppressibleMsgBox(CustomMessage('NeedsX64'), mbCriticalError, MB_OK, IDOK)
  else if (Version.Major < 10) or ((Version.Major = 10) and (Version.Build < OldestBuild)) then
    SuppressibleMsgBox(FmtMessage(CustomMessage('NeedsWindows'), [IntToStr(Version.Build)]), mbCriticalError, MB_OK, IDOK)
  else
    Result := True;
end;

{ Windows does not let anyone open the file of a running program for writing. Nothing is written here. }
function InUse(const FileName: String): Boolean;
var
  Stream: TFileStream;
begin
  Result := False;
  if FileExists(FileName) then
  begin
    try
      Stream := TFileStream.Create(FileName, fmOpenReadWrite or fmShareDenyNone);
      Stream.Free;
    except
      Result := True;
    end;
  end;
end;

function AppInUse: Boolean;
var
  Dir: String;
begin
  Dir := ExpandConstant('{app}\');
  Result := InUse(Dir + '{#AppExe}') or InUse(Dir + 'TaskRoom.Watchdog.exe') or InUse(Dir + 'taskroomctl.exe');
end;

{ Asks the running app to exit and waits until its files are free. It puts all windows back and restores the sound of
  muted programs before it ends, so it must never be ended by force. Returns False if it is still there afterwards. }
function AskToExit: Boolean;
var
  Ctl: String;
  Code, Waits: Integer;
begin
  Ctl := ExpandConstant('{app}\taskroomctl.exe');
  if FileExists(Ctl) then
  begin
    { 0: it is exiting now. 4: it was not running. }
    if Exec(Ctl, 'exit', '', SW_HIDE, ewWaitUntilTerminated, Code) then
    begin
      Log('taskroomctl exit: ' + IntToStr(Code));
      if Code = 0 then
        WasRunning := True;
    end
    else
      Log('taskroomctl did not start: ' + SysErrorMessage(Code));
  end;
  Waits := 0;
  while AppInUse and (Waits < 80) do
  begin
    Sleep(250);
    Waits := Waits + 1;
  end;
  Result := not AppInUse;
end;

function WasRunningBefore: Boolean;
begin
  Result := WasRunning;
end;

{ Called before the first file is replaced. A message stops here, and the user can go back and try again. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not AskToExit then
    Result := CustomMessage('StillRunning');
end;

{ "Start with Windows" is switched on in the app. An entry that belongs to a copy in another folder is left alone. }
procedure RemoveAutostart;
var
  Command: String;
begin
  if RegQueryStringValue(HKEY_CURRENT_USER, RunKey, RunValue, Command) then
    if Pos(Lowercase(ExpandConstant('{app}\')), Lowercase(Command)) > 0 then
    begin
      RegDeleteValue(HKEY_CURRENT_USER, RunKey, RunValue);
      RegDeleteValue(HKEY_CURRENT_USER, ApprovedKey, RunValue);
    end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    while not AskToExit do
      if SuppressibleMsgBox(CustomMessage('StillRunning'), mbError, MB_RETRYCANCEL, IDCANCEL) <> IDRETRY then
        Abort;
    RemoveAutostart;
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    { Kept unless the user says yes. A silent uninstall keeps it. }
    Data := ExpandConstant('{localappdata}\{#AppName}');
    if DirExists(Data) and not UninstallSilent then
      if SuppressibleMsgBox(FmtMessage(CustomMessage('DeleteData'), [Data]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
        DelTree(Data, True, True, True);
  end;
end;
