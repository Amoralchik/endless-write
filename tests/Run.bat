@echo off
rem All tests that do not touch the keyboard. The settings window is opened off-screen, and the strip shows for a few seconds.
rem "Run.bat download" also downloads one language into a temporary folder.
setlocal
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
set "S=%~dp0..\src"
set "OUT=%TEMP%\endless-write-tests"
if not exist "%OUT%" mkdir "%OUT%"
"%FW%\csc.exe" -nologo -codepage:65001 -main:Endless.LayoutTests -out:"%OUT%\LayoutTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" "%S%\*.cs" "%~dp0LayoutTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -main:Endless.KeyTests -out:"%OUT%\KeyTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" "%S%\*.cs" "%~dp0KeyTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -main:Endless.SettingsTests -out:"%OUT%\SettingsTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" -resource:"%S%\SettingsWindow.xaml",SettingsWindow.xaml -resource:"%S%\Styles.xaml",Styles.xaml -resource:"%S%\Rewriter.xaml",Rewriter.xaml -resource:"%S%\Checker.xaml",Checker.xaml -resource:"%S%\..\CHANGELOG.md",CHANGELOG.md -resource:"%S%\..\LICENSE",LICENSE "%S%\*.cs" "%~dp0SettingsTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -main:Endless.AiTests -out:"%OUT%\AiTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" -resource:"%S%\SettingsWindow.xaml",SettingsWindow.xaml -resource:"%S%\Styles.xaml",Styles.xaml -resource:"%S%\Rewriter.xaml",Rewriter.xaml -resource:"%S%\Checker.xaml",Checker.xaml -resource:"%S%\..\CHANGELOG.md",CHANGELOG.md -resource:"%S%\..\LICENSE",LICENSE "%S%\*.cs" "%~dp0AiTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -main:Endless.CheckerTests -out:"%OUT%\CheckerTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" -resource:"%S%\SettingsWindow.xaml",SettingsWindow.xaml -resource:"%S%\Styles.xaml",Styles.xaml -resource:"%S%\Rewriter.xaml",Rewriter.xaml -resource:"%S%\Checker.xaml",Checker.xaml -resource:"%S%\..\CHANGELOG.md",CHANGELOG.md -resource:"%S%\..\LICENSE",LICENSE "%S%\*.cs" "%~dp0CheckerTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -main:Endless.BackupTests -out:"%OUT%\BackupTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" -resource:"%S%\SettingsWindow.xaml",SettingsWindow.xaml -resource:"%S%\Styles.xaml",Styles.xaml -resource:"%S%\Rewriter.xaml",Rewriter.xaml -resource:"%S%\Checker.xaml",Checker.xaml -resource:"%S%\..\CHANGELOG.md",CHANGELOG.md -resource:"%S%\..\LICENSE",LICENSE "%S%\*.cs" "%~dp0BackupTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -main:Endless.PredictorTests -out:"%OUT%\PredictorTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" -resource:"%S%\SettingsWindow.xaml",SettingsWindow.xaml -resource:"%S%\Styles.xaml",Styles.xaml -resource:"%S%\Rewriter.xaml",Rewriter.xaml -resource:"%S%\Checker.xaml",Checker.xaml -resource:"%S%\..\CHANGELOG.md",CHANGELOG.md -resource:"%S%\..\LICENSE",LICENSE "%S%\*.cs" "%~dp0PredictorTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -main:Endless.LocalModelsTests -out:"%OUT%\LocalModelsTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" -resource:"%S%\SettingsWindow.xaml",SettingsWindow.xaml -resource:"%S%\Styles.xaml",Styles.xaml -resource:"%S%\Rewriter.xaml",Rewriter.xaml -resource:"%S%\Checker.xaml",Checker.xaml -resource:"%S%\..\CHANGELOG.md",CHANGELOG.md -resource:"%S%\..\LICENSE",LICENSE "%S%\*.cs" "%~dp0LocalModelsTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -main:Endless.StripTests -out:"%OUT%\StripTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" "%S%\*.cs" "%~dp0StripTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -optimize -out:"%OUT%\EngineTests.exe" "%S%\Speller.cs" "%S%\Typos.cs" "%S%\Vocabulary.cs" "%S%\Engine.cs" "%S%\Phrases.cs" "%S%\Packs.cs" "%S%\Pairs.cs" "%~dp0EngineTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -optimize -out:"%OUT%\TypingTests.exe" "%S%\Typing.cs" "%~dp0TypingTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -optimize -out:"%OUT%\PunctuationTests.exe" "%S%\Punctuation.cs" "%~dp0PunctuationTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -optimize -out:"%OUT%\MixupsTests.exe" "%S%\Typos.cs" "%S%\Vocabulary.cs" "%S%\Punctuation.cs" "%S%\Mixups.cs" "%~dp0MixupsTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -optimize -out:"%OUT%\PairsTests.exe" "%S%\Speller.cs" "%S%\Typos.cs" "%S%\Vocabulary.cs" "%S%\Engine.cs" "%S%\Phrases.cs" "%S%\Packs.cs" "%S%\Pairs.cs" "%~dp0PairsTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -optimize -main:Endless.PhrasesTests -out:"%OUT%\PhrasesTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" "%S%\*.cs" "%~dp0PhrasesTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -optimize -main:Endless.SlipTests -out:"%OUT%\SlipTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" "%S%\*.cs" "%~dp0SlipTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -optimize -main:Endless.PracticeTests -out:"%OUT%\PracticeTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" "%S%\*.cs" "%~dp0PracticeTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -optimize -main:Endless.ProofreaderTests -out:"%OUT%\ProofreaderTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" "%S%\*.cs" "%~dp0ProofreaderTests.cs" || exit /b 1
"%FW%\csc.exe" -nologo -codepage:65001 -optimize -main:Endless.ShortcutsTests -out:"%OUT%\ShortcutsTests.exe" "@%S%\references.rsp" -lib:"%FW%\WPF" "%S%\*.cs" "%~dp0ShortcutsTests.cs" || exit /b 1
"%OUT%\EngineTests.exe" "%~dp0..\data" "%~dp0typos.txt" || exit /b 1
"%OUT%\PunctuationTests.exe" || exit /b 1
"%OUT%\TypingTests.exe" || exit /b 1
"%OUT%\MixupsTests.exe" "%~dp0..\data" || exit /b 1
"%OUT%\PairsTests.exe" "%~dp0..\data" || exit /b 1
"%OUT%\PhrasesTests.exe" "%~dp0..\data" || exit /b 1
"%OUT%\SlipTests.exe" "%~dp0..\data" || exit /b 1
"%OUT%\ProofreaderTests.exe" "%~dp0..\data" || exit /b 1
"%OUT%\ShortcutsTests.exe" "%~dp0..\data" || exit /b 1
"%OUT%\PracticeTests.exe" || exit /b 1
"%OUT%\LayoutTests.exe" || exit /b 1
"%OUT%\KeyTests.exe" || exit /b 1
"%OUT%\StripTests.exe" || exit /b 1
"%OUT%\AiTests.exe" || exit /b 1
"%OUT%\CheckerTests.exe" || exit /b 1
"%OUT%\BackupTests.exe" "%~dp0..\data" || exit /b 1
"%OUT%\PredictorTests.exe" "%~dp0..\data" || exit /b 1
"%OUT%\LocalModelsTests.exe" "%~dp0..\data" || exit /b 1
"%OUT%\SettingsTests.exe" %1 "%~dp0..\data" || exit /b 1
