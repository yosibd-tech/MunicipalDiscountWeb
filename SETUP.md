# MunicipalDiscountWeb — התקנה והפעלה

גרסת web של טופס "בדיקת זכאות להנחה — מבחן הכנסה".
רץ על מחשב המנהל (יחד עם SQL Server), העובדים ניגשים מהדפדפן בלבד.

> **קובץ רישום אוכלוסין — כך הוחלט (ספטמבר 2026):** הקובץ `YOSSI-APP-DATA.xlsx`
> יושב ב**תיקייה מאובטחת בתוך תיקייה משותפת** בשרת, והאפליקציה קוראת אותו
> כקובץ רגיל בנתיב UNC (`RegistrySource = disk`, ברירת המחדל). מסד הנתונים הוא
> SQL Server Standard.
>
> קריאה מ-SharePoint/OneDrive (`RegistrySource = graph`,
> [docs/Entra_RegistryReader_Access.md](docs/Entra_RegistryReader_Access.md))
> **אינה בשימוש** — מתועדת למקרה שההחלטה תשתנה.

---

## 0. התקנה במחשב חדש — עם תוכנת ההתקנה (הדרך הרגילה)

תוכנת התקנה אחת לשרת (מחשב המנהל) מתקינה את **שלוש** האפליקציות: אתר ה-web
(תמיד), אפליקציית ההנחות לשולחן העבודה ואפליקציית הגביה MonicipalYBD
(שתיהן מסומנות מראש, אפשר לבטל). במחשבי העובדים לא מתקינים דבר.

הסעיפים 1–7 שלמטה הם הדרך הידנית לאתר בלבד, למקרה שתוכנת ההתקנה נכשלת.

### א. במחשב הפיתוח — הכנת החבילה

1. **בניית החבילה** — עם מספר גרסה (שנה.חודש.מספר, למשל `2026.10.1`; הבאה באותו חודש `2026.10.2`):
   ```powershell
   powershell -ExecutionPolicy Bypass -File C:\Users\User\source\repos\MunicipalDiscountWeb\build_install_package.ps1 -Version 2026.10.1
   ```
   לפני הבנייה הסקריפט בודק שלכל טבלה / תצוגה / פרוצדורה / פונקציה במסד הפיתוח יש
   סקריפט ב-`MonicipalYBD\Database\Migrations` — אם חסר, הבנייה נעצרת ומפרטת מה חסר.
   נוצרת התיקייה `C:\MunicipalDiscountWeb\InstallPackage_2026.10.1`:
   `Setup\` (תוכנת ההתקנה — רצה גם במחשב בלי .NET), `app\` (אתר ה-web),
   `desktop\` (אפליקציית ההנחות), `ybd\` (אפליקציית הגביה + סקריפטי ה-Python שלה),
   `Database\Migrations\` (סקריפטי מסד הנתונים), `VERSION.txt`, `SETUP.md`.
   אחרי כל שינוי קוד — לבנות גרסה חדשה ולהתקין שוב על השרת (ראו למטה).
2. **אין צורך בגיבוי מסד הנתונים** — תוכנת ההתקנה בונה את המסד בעצמה (ראו ב.5).
3. **קובץ רישום אוכלוסין** `YOSSI-APP-DATA.xlsx`.
4. להעתיק את תיקיית החבילה ואת קובץ הרישום לדיסק און קי.

### ב. במחשב החדש — לפי הסדר

1. **SQL Server** — גרסה **2022 ומעלה**. בזמן ההתקנה:
   - Authentication Mode: **Mixed Mode**, ולהגדיר סיסמה ל-`sa`.
   - מומלץ להתקין גם SSMS.
2. **מסד הנתונים — לא עושים דבר.** תוכנת ההתקנה (שלב 5) יוצרת אותו אם הוא לא קיים
   (תמיד במיון עברי `Hebrew_CI_AS`), בונה את כל הטבלאות, המפתחות, התצוגות,
   הפרוצדורות והפונקציות, וטוענת נתוני פתיחה כלליים (סוגי הליכים, סטטוסים, בנקים,
   פרמטרים, סוגי נכסים / שירות, קודי הנחה ועוד) ומשתמש `admin` / `admin`.
   במסד קיים היא מריצה רק את הסקריפטים החדשים. כל סקריפט שרץ נרשם ב-`tbDbSchemaVersions`.
   **האפליקציות עצמן לא יוצרות ולא משנות דבר במסד** — בהפעלה הן רק בודקות שהמסד
   הותקן ושהוא בגרסה שהן צריכות; אחרת הן מודיעות ונסגרות (המשימות המתוזמנות
   כותבות FAILED ביומן, האתר מציג "האתר אינו זמין").
   בתוכנת ההתקנה יש לחלק מסד הנתונים כפתורים משלו:
   - **יצירה / עדכון מסד נתונים** — רק המסד, בלי להתקין אפליקציות (מסד חדש, עדכון,
     או בדיקה שהמסד שלם).
   - **איפוס משתמש admin** — כשאף אחד לא מצליח להיכנס: admin / admin, פעיל ומנהל.
3. **.NET** — מ-https://dotnet.microsoft.com/download/dotnet/8.0 :
   - **ASP.NET Core Runtime 8 — Hosting Bundle** (חובה, לאתר).
   - **.NET Desktop Runtime 8 — x64** (לאפליקציית ההנחות ולאפליקציית הגביה).
4. **Python** (לכפתורי העיבוד והייבוא של שתי אפליקציות שולחן העבודה; האתר לא צריך):
   - Python 3 מ-python.org — בהתקנה לבחור **Customize installation** ולסמן
     **Install Python for all users** וגם **Add python.exe to PATH**. בלי "all users"
     Python נכנס לתיקיית המשתמש, וחשבון ההרצה של המשימות לא יוכל להשתמש בו
     (ההתקנה עוצרת ומודיעה על כך).
   - הספריות: `py -m pip install pandas openpyxl pyodbc xlrd`
   - **ODBC Driver 17 for SQL Server** מאתר Microsoft (הסקריפטים מתחברים דרכו).
   אפשר גם אחרי ההתקנה — ואז להריץ את תוכנת ההתקנה שוב, כדי שתרשום את נתיב ה-Python.
5. **הרצת** `InstallPackage\Setup\MunicipalDiscountWeb.Setup.exe` (מבקש הרשאות מנהל).
   תיקיות המקור (`app`, `desktop`, `ybd`) ושרת ה-SQL ממולאים לבד. להזין סיסמת `sa`,
   ללחוץ **בדוק חיבור**, ואז **התקן**.
   ההתקנה: בודקת .NET → מעתיקה → יוצרת תיקייה מאובטחת לקובץ הרישום → כותבת
   `appsettings.json` (סיסמה מוצפנת למחשב הזה) → **יוצרת / מעדכנת את המסד ובודקת
   שהוא שלם** → בודקת את החיבור → כותבת
   `FamilyRegistryDir` / `FamilyRegistryFile` ב-`tbMainParameters` → מתקינה ומפעילה
   את השירות → פותחת את הפורט בחומת האש → בודקת שהאתר עונה → יוצרת קיצורי דרך לאתר
   → מתקינה את אפליקציית ההנחות (קיצור "ניהול הנחות") → מתקינה את אפליקציית הגביה
   (קיצור "ניהול גביית ארנונה"), ומעדכנת ב-`tbGAppSettings` את הנתיבים שלה
   (`PythonExePath`, `PythonScriptsDir`, `AssetsKindJsonPath`) → יוצרת את 4 המשימות
   המתוזמנות של אפליקציית הגביה → רושמת את גרסת החבילה (`InstalledVersion`).
6. **להעתיק** את `YOSSI-APP-DATA.xlsx` לתיקייה המאובטחת
   (ברירת מחדל `C:\MunicipalDiscount\SecureData\FamilyRegistry`).
7. **לבדוק** מדפדפן במחשב אחר ברשת: `http://<שם-המחשב>:5000`.
8. **ברשות חדשה — כניסה ראשונה** לאפליקציית הגביה עם `admin` / `admin`, ואז:
   - **להחליף את סיסמת admin** ב"משתמשים והרשאות", ולהוסיף את העובדים.
   - **פרטי הרשות** (שם ומספר — השם מודפס בתצהירים): אפליקציית הגביה מבקשת אותם
     בכניסה הראשונה ולא ממשיכה בלעדיהם. אחר כך אפשר לשנות אותם בכפתור "פרטי הרשות"
     בלשונית ההגדרות.
   - **נתוני הרשות** שנטענו כנקודת פתיחה — לבדוק ולתקן במסכים: סוגי נכסים,
     סוגי שירות, עמודות אקסל, קודי הנחה ותעריפים, בנקים, משרדי עו"ד, מוסרים.
   - **הגדרות SMTP** (חשבון הדואר והסיסמה — נשמרת מוצפנת).

**קיצורי דרך לאתר:** ההתקנה יוצרת את הקובץ `בדיקת זכאות להנחה.url` —
על שולחן העבודה של השרת, ועותק ב-`C:\MunicipalDiscountWeb\` (ליד תיקיית ההתקנה).
את העותק מעתיקים לשולחן העבודה של כל עובד. **במחשבי העובדים לא מתקינים דבר** —
רק הקיצור הזה ודפדפן.

אפשר להריץ את תוכנת ההתקנה שוב בכל עת (עדכון גרסה, תיקון שם שרת) — כל שלב
בודק מה כבר קיים. `appsettings.json` הקודם נשמר כ-`appsettings.json.bak`.

**הודעות שגיאה נפוצות** — תוכנת ההתקנה מסבירה אותן בעברית:
כניסה נדחתה (אין Mixed Mode / `sa` מושבת), שרת לא נמצא (שם מופע שגוי / שירות SQL
לא פועל), סקריפט מסד נתונים שנכשל (המסד מוחזר למצבו הקודם, וההודעה מציינת איזה
סקריפט), מסד קיים שאינו תואם (ההודעה מפרטת מה חסר).

**לא כלול בחבילה:** Python, הספריות שלו ו-ODBC Driver 17 (שלב 4).

**משימות מתוזמנות (אפליקציית הגביה)** — ההתקנה יוצרת אותן, בשעות שהיו במחשב הפיתוח:

| שעה | משימה |
|---|---|
| 18:40 | `MonicipalYBD - Daily Reports` — דוחות יומיים ומייל למנהל |
| 19:00 | `MonicipalYBD - עדכון תקבולים דחויים` |
| 20:00 | `MonicipalYBD - עידכון עיקולי בנקים` |
| 21:00 | `MonicipalYBD - עידכון ק_חייבים דוח 24` |
| ראשון 13:00 | `MonicipalYBD - גיבוי שבועי` — גיבוי מסד הנתונים (של שלוש האפליקציות) + קבצי ההגדרות ורישום האוכלוסין |
| בהפעלת המחשב | `MonicipalYBD - השלמת ריצות` (רק ב-SQL Server Agent) — מריץ משימות שהוחמצו כשהמחשב היה כבוי |

- **היכן הן רצות נקבע לבד:** אם SQL Server הוא מהדורת Standard ומעלה ונמצא במחשב
  הזה — הן נוצרות כמשימות **SQL Server Agent** (ההתקנה מפעילה את שירות ה-Agent, נותנת
  לחשבון את ההרשאה "Log on as a batch job" ומוחקת משימות Windows באותם שמות).
  במהדורת Express — הן נוצרות כמשימות Windows (Task Scheduler), שמשלימות ריצה
  שהוחמצה בעצמן.
- **חשבון ההרצה:** ברירת המחדל היא `MonicipalYBD-Runner` — חשבון Windows ייעודי
  שההתקנה יוצרת, עם סיסמה אקראית שאיש לא צריך לדעת ושלא פגה. הוא לא שייך לאף אדם,
  ולכן המשימות ממשיכות לרוץ גם כשהמנהל מתחלף. הוא מוסתר ממסך הכניסה ל-Windows,
  ומקבל הרשאה לתיקייה `C:\MonicipalYBD` ולתיקיית רישום האוכלוסין (קריאה בלבד).
  אפשר להזין במקומו חשבון אישי עם הסיסמה שלו — לא מומלץ.
- הן רצות **גם כשאיש אינו מחובר** למחשב. ב-SQL Server Agent: אם הסיסמה של חשבון
  אישי משתנה, מסך "תיזמון משימות" באפליקציה מציג פס אדום ומבקש את הסיסמה החדשה.
- **הגיבוי השבועי** נשמר ב-`C:\MonicipalYBD\Backups` (8 האחרונים), ועותק נוסף נשמר
  בכונן USB שמוגדר בפרמטר `BackupUsbDir` (למשל `E:\גיבוי גביה`) — **רק אם הכונן מוצפן
  ב-BitLocker To Go**, כי הגיבוי מכיל את כל נתוני התושבים. אם הגיבוי לא הצליח 8 ימים,
  או שהכונן לא מחובר / לא מוצפן — מופיעה הודעה בכניסה לאפליקציית הגביה (למי שמנהל
  את המשימות), בכניסה לאפליקציית ההנחות (למנהל), ובמייל הדוחות היומי.
- קבצי הייבוא (דוח 24, עיקולי בנקים, הסדרים) צריכים להגיע מעתה **לתיקיות הייבוא בשרת**.

---

## 1. דרישות

| | |
|---|---|
| מחשב מארח | מחשב המנהל — אותו מחשב שבו רץ SQL Server |
| Runtime | ASP.NET Core Runtime 8.0 (או .NET 8 SDK) |
| הרשאות | חשבון עם הרשאת התקנת שירות (Administrator) |
| מחשבי עובדים | דפדפן בלבד — אין צורך בהתקנה |

חשוב: הסיסמה ב-`appsettings.json` מוצפנת ב-DPAPI בהיקף **LocalMachine**.
היא ניתנת לפענוח רק במחשב שבו הורץ `MunicipalDiscount.SecretsSetup.exe`.
אם מעבירים את האפליקציה למחשב אחר — יש להריץ שם את SecretsSetup מחדש
ולהעתיק את הערך החדש לשדה `EncryptedPassword`.

---

## 2. הגדרות

### `appsettings.json`

```jsonc
{
  "Urls": "http://0.0.0.0:5000",       // 0.0.0.0 = מאזין לכל הרשת, לא רק localhost
  "ConnectionString": { ... },          // זהה לזה של אפליקציית הדסקטופ
  "FamilyRegistry": {
    "Directory": "C:\\...\\תיקיית רישום אוכלוסין",
    "FileNamePattern": "רישום אוכלוסין.xlsx",   // {client} יוחלף במספר הלקוח
    "AdultAge": 18
  }
}
```

### `tbMainParameters` (גובר על appsettings)

| Key | משמעות |
|---|---|
| `FamilyRegistryDir` | תיקיית קובץ רישום אוכלוסין |
| `FamilyRegistryFile` | שם הקובץ; `{client}` יוחלף במספר הלקוח |
| `FamilyRegistryAdultAge` | גיל בגירות לצורך הזנת הכנסה (ברירת מחדל 18) |

כך אפשר לשנות נתיב מתוך ManParametersForm בלי לפרסם מחדש.
הערכים נקראים פעם אחת בעליית התהליך — לאחר שינוי יש להפעיל מחדש את השירות.

---

## 3. בדיקה מקומית (לפני התקנה כשירות)

```powershell
cd C:\Users\User\source\repos\MunicipalDiscountWeb\MunicipalDiscountWeb
dotnet run
```

פתח בדפדפן: `http://localhost:5000` — אמור להפנות למסך כניסה.
הכניסה היא עם אותם שם משתמש וסיסמה של אפליקציית הדסקטופ (טבלת `tbUsers`).

---

## 4. פרסום

```powershell
dotnet publish C:\Users\User\source\repos\MunicipalDiscountWeb\MunicipalDiscountWeb\MunicipalDiscountWeb.csproj -c Release -o C:\MunicipalDiscountWeb\app
```

---

## 5. התקנה כשירות Windows

ב-PowerShell **כמנהל**:

```powershell
sc.exe create MunicipalDiscountWeb `
    binPath= "C:\MunicipalDiscountWeb\app\MunicipalDiscountWeb.exe" `
    start= auto `
    DisplayName= "Municipal Discount Web"

sc.exe description MunicipalDiscountWeb "טופס בדיקת זכאות להנחה - גרסת web"
sc.exe start MunicipalDiscountWeb
```

שים לב לרווח אחרי `binPath=` ו-`start=` — זו תחביר של `sc.exe` ולא טעות.

### חשוב: הרשאות לתיקייה המאובטחת של קובץ רישום האוכלוסין

הקובץ יושב בתיקייה מאובטחת בתוך התיקייה המשותפת, ולכן **חשבון השירות חייב
הרשאת קריאה על אותה תיקייה**.

שירות Windows רץ כברירת מחדל תחת `LocalSystem`, שניגש לשיתוף ברשת בשם
**חשבון המחשב** — ברוב המקרים הוא יידחה, והדף יציג שגיאה שהקובץ לא נמצא.

הפתרון: להריץ את השירות תחת חשבון שיש לו קריאה על התיקייה המאובטחת:

```powershell
sc.exe config MunicipalDiscountWeb obj= ".\שם_המשתמש" password= "הסיסמה"
sc.exe stop MunicipalDiscountWeb
sc.exe start MunicipalDiscountWeb
```

לחלופין — להצביע על נתיב רשת (UNC) של תיקייה משותפת במקום תיקייה מסונכרנת.

### פקודות שימושיות

```powershell
sc.exe query  MunicipalDiscountWeb     # מצב השירות
sc.exe stop   MunicipalDiscountWeb
sc.exe delete MunicipalDiscountWeb     # הסרה
```

לוגים: Event Viewer → Windows Logs → Application.

---

## 6. פתיחת הפורט בחומת האש

בלי זה האתר יעבוד רק על מחשב המנהל עצמו:

```powershell
netsh advfirewall firewall add rule `
    name="MunicipalDiscountWeb 5000" `
    dir=in action=allow protocol=TCP localport=5000
```

---

## 7. גישה מהעובדים

```
http://<שם-המחשב-של-המנהל>:5000
```

לדוגמה: `http://DESKTOP-MUPUTRI:5000`

מומלץ ליצור קיצור דרך בשולחן העבודה של כל עובד.
אם שם המחשב לא נפתר ברשת — יש להשתמש בכתובת IP קבועה.

---

## 8. הערות אבטחה

- התעבורה היא **HTTP ולא HTTPS** — מתאים לרשת פנימית סגורה בלבד.
  אם האתר ייחשף מחוץ לרשת המוסדית, חובה להוסיף HTTPS.
- סיסמאות ב-`tbUsers` שמורות **ללא הצפנה** (כך גם באפליקציית הדסקטופ).
  מומלץ לעבור ל-hash בהמשך — שינוי שצריך להיעשות בשתי האפליקציות יחד.
- פרטי החיבור ל-SQL קיימים רק על מחשב המנהל. למחשבי העובדים אין גישה
  ישירה למסד הנתונים — שיפור לעומת המצב שבו כל עובד מריץ את אפליקציית הדסקטופ.

---

## 9. מבנה הפרויקט

```
MunicipalDiscountWeb/
├─ SETUP.md
├─ build_install_package.ps1          בניית חבילת ההתקנה (סעיף 0)
├─ MunicipalDiscountWeb.sln
├─ MunicipalDiscountWeb.Setup/        תוכנת ההתקנה (Installer.cs = השלבים, SetupForm.cs = המסך)
└─ MunicipalDiscountWeb/
   ├─ Program.cs                       הפעלה, אימות, רישום שירותים
   ├─ appsettings.json
   ├─ Classes/
   │  ├─ DatabaseConfig.cs             עותק מאפליקציית הדסקטופ
   │  └─ SecretProtector.cs            עותק — ה-Entropy חייב להישאר זהה
   ├─ Models/                          FamilyMember, ClientInfo, EligibilityResult
   ├─ Services/
   │  ├─ AppParameters.cs              קריאת tbMainParameters
   │  ├─ UserService.cs                אימות מול tbUsers / tbUserPermissions
   │  ├─ EligibilityService.cs         כל ה-SQL של חישוב ואישור ההנחה
   │  └─ FamilyRegistryService.cs      קריאת קובץ רישום אוכלוסין (Excel)
   ├─ Components/
   │  ├─ Layout/MainLayout.razor
   │  └─ Pages/
   │     ├─ Login.razor                מסך כניסה
   │     └─ EligibilityCheck.razor     הטופס עצמו
   └─ wwwroot/app.css                  עיצוב RTL בצבעי המערכת
```
