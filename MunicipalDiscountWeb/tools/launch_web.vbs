' Launches the dev build of MunicipalDiscountWeb and opens the default
' browser to it. The exe is a console app, so it stays running in a window;
' this VBS starts it MINIMIZED (to the taskbar — right-click there to close
' it) and passes --contentRoot so wwwroot (which lives in the project folder,
' not next to the exe under bin\Debug) is found.
Option Explicit

Dim sh, env, proj, exe, url, args
Set sh = CreateObject("WScript.Shell")

' So appsettings.Development.json loads and dev-time errors show in full.
Set env = sh.Environment("PROCESS")
env("ASPNETCORE_ENVIRONMENT") = "Development"
' Demo-DB switch: DatabaseService / DatabaseConfig honour this and use it as
' the Database name instead of the one in appsettings.json, so the shortcut
' runs against YBD_Demo without touching the real-DB config.
env("MUNICIPAL_DB_NAME") = "YBD_Demo"

proj = "C:\Users\User\source\repos\MunicipalDiscountWeb\MunicipalDiscountWeb"
exe  = proj & "\bin\Debug\net8.0-windows\MunicipalDiscountWeb.exe"
url  = "http://localhost:5000/"

args = """" & exe & """ --contentRoot """ & proj & """"

sh.CurrentDirectory = proj
' 7 = show minimized, no focus. False = do not wait.
sh.Run args, 7, False

' Give Kestrel a moment to bind to :5000 before the browser hits it.
WScript.Sleep 1500
sh.Run url, 1, False
