using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace InterviewCorgi
{
    public class ModelConfig
    {
        public string BaseUrl = "";
        public string Model = "";
        public string ApiKey = "";
        public string Protocol = "OpenAI";
    }

    public class MaterialDocument
    {
        public string Name = "";
        public string Content = "";
    }

    public class AppSettings
    {
        public ModelConfig Speech = new ModelConfig();
        public ModelConfig Answer = new ModelConfig();
        public ModelConfig Vision = new ModelConfig();
        public string Materials = "";
        public string Prompt = "根据当前问题和提供的真实资料，给出准确、简洁、便于阅读的回答。不要编造个人经历或数据。对于不明确的问题先指出需要澄清之处。";
        public string Hotwords = "";
        public string MaterialMode = "直接使用文字";
        public double AnswerDelay = 1;
        public double BackgroundOpacity = .8;
        public double TextOpacity = 1;
        public double FontSize = 15;
        public double LineHeight = 1.5;
        public double QuestionOpacity = .8;
        public string BackgroundColor = "#172033";
        public string TextColor = "#F8FAFC";
        public string QuestionColor = "#93C5FD";
        public double InterviewWidth = 420;
        public double InterviewHeight = 520;
        public double PracticeWidth = 540;
        public double PracticeHeight = 620;
        public bool MouseTriggerEnabled = true;
        public bool Thinking = false;
        public bool DoubleShot = false;
        public string AnswerStyle = "简洁";
        public string CodeLanguage = "自动识别";
        public string ResponseLanguage = "跟随题目";
        public string CodeOutput = "完整可运行代码";
        public string Database = "自动识别";
        public string Formula = "Markdown + LaTeX";
        public string AnswerScope = "全部题目";
        public string TranslationLanguage = "自动识别";
        public string TablePlatform = "自动识别";
        public string PracticePrompt = "请先给出答案，再解释关键步骤。";
        public bool WheelInterview = true, WheelPractice = true;
        public int InputSettingsVersion;
        public Dictionary<string, int[]> ShortcutKeys = new Dictionary<string, int[]>();
        public bool RightDragEnabled = false;
        public double InterviewLeft = -1, InterviewTop = -1, PracticeLeft = -1, PracticeTop = -1;
        public string QuestionBackground = "#334155";
        public double QuestionBackgroundOpacity = .35, ListeningOpacity = .7, QuestionFontSize = 14;
        public Dictionary<string, int[]> Hotkeys = new Dictionary<string, int[]>();
        public List<MaterialDocument> Documents = new List<MaterialDocument>();
    }

    public class QaRecord
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string Question = "";
        public string Answer = "";
        public string Status = "等待中";
        public string CreatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        public string ScreenshotPath = "";
        public string SecondScreenshotPath = "";
        public string Error = "";
        public bool Thinking;
        public PracticePreferences Preferences;
    }

    public class InterviewSession
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string Name = "模拟面试";
        public string StartedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        public string EndedAt = "";
        public List<QaRecord> Records = new List<QaRecord>();
    }

    public class RecordFile
    {
        public List<InterviewSession> Sessions = new List<InterviewSession>();
        public List<QaRecord> Practice = new List<QaRecord>();
    }

    public class AppStore
    {
        private readonly object sync = new object();
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("InterviewCorgi.credentials.v1");
        public AppSettings Settings;
        public List<InterviewSession> Sessions;
        public List<QaRecord> Practice;
        public string DataDirectory { get; private set; }
        public string LoadWarning { get; private set; }

        public AppStore() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InterviewCorgi")) { }
        public AppStore(string directory)
        {
            DataDirectory = Path.GetFullPath(directory);
            Directory.CreateDirectory(DataDirectory);
            Settings = Load<AppSettings>("settings.json") ?? new AppSettings();
            Settings.Speech = Settings.Speech ?? new ModelConfig();
            Settings.Answer = Settings.Answer ?? new ModelConfig();
            Settings.Vision = Settings.Vision ?? new ModelConfig();
            Settings.Documents = Settings.Documents ?? new List<MaterialDocument>();
            Settings.Hotkeys = Settings.Hotkeys ?? new Dictionary<string, int[]>();
            ShortcutKeys.Upgrade(Settings);
            if(Settings.AnswerStyle=="简洁解析")Settings.AnswerStyle="简洁";
            if(Settings.AnswerStyle=="标准解答")Settings.AnswerStyle="标准";
            if(Settings.AnswerStyle=="详细讲解")Settings.AnswerStyle="详细";
            DecodeKey(Settings.Speech); DecodeKey(Settings.Answer); DecodeKey(Settings.Vision);
            RecordFile data = Load<RecordFile>("records.json") ?? new RecordFile();
            Sessions = data.Sessions ?? new List<InterviewSession>();
            Practice = data.Practice ?? new List<QaRecord>();
            foreach (InterviewSession session in Sessions)
            {
                session.Records = session.Records ?? new List<QaRecord>();
                // A running session cannot survive a process restart.
                if (string.IsNullOrEmpty(session.EndedAt)) session.EndedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                foreach (QaRecord record in session.Records) MarkInterrupted(record);
            }
            foreach (QaRecord record in Practice) MarkInterrupted(record);
        }

        private static void MarkInterrupted(QaRecord record)
        {
            if (record.Status == "生成中" || record.Status == "等待中" || record.Status == "识别中") {
                record.Status = "已中断（程序退出）";
                record.Error = "上次程序退出时任务尚未完成，已保留截图和已生成的内容。";
            }
        }

        private static JavaScriptSerializer Serializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 64 * 1024 * 1024, RecursionLimit = 100 };
        }

        private T Load<T>(string name) where T : class
        {
            string path = Path.Combine(DataDirectory, name);
            if (!File.Exists(path)) return null;
            try { return Serializer().Deserialize<T>(File.ReadAllText(path, Encoding.UTF8)); }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is ArgumentException || ex is InvalidOperationException)) throw;
                string backup = path + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmssfff");
                File.Copy(path, backup, false);
                LoadWarning = "部分本地数据无法读取，原文件已备份：" + Path.GetFileName(backup);
                if (File.Exists(path + ".bak"))
                {
                    try { return Serializer().Deserialize<T>(File.ReadAllText(path + ".bak", Encoding.UTF8)); }
                    catch { }
                }
                return null;
            }
        }

        private static string Encode(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            byte[] plain = Encoding.UTF8.GetBytes(value);
            try { return "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser)); }
            finally { Array.Clear(plain, 0, plain.Length); }
        }

        private void DecodeKey(ModelConfig config)
        {
            if (string.IsNullOrEmpty(config.ApiKey)) return;
            try
            {
                if (!config.ApiKey.StartsWith("dpapi:", StringComparison.Ordinal)) throw new CryptographicException();
                byte[] plain = ProtectedData.Unprotect(Convert.FromBase64String(config.ApiKey.Substring(6)), Entropy, DataProtectionScope.CurrentUser);
                try { config.ApiKey = Encoding.UTF8.GetString(plain); }
                finally { Array.Clear(plain, 0, plain.Length); }
            }
            catch
            {
                config.ApiKey = "";
                LoadWarning = "有 API Key 无法解密，请在当前 Windows 用户下重新填写。";
            }
        }

        public void SaveSettings()
        {
            lock (sync)
            {
                // Clone before protection so live API calls always see the original secret.
                JavaScriptSerializer json = Serializer();
                AppSettings stored = json.Deserialize<AppSettings>(json.Serialize(Settings));
                stored.Speech.ApiKey = Encode(stored.Speech.ApiKey);
                stored.Answer.ApiKey = Encode(stored.Answer.ApiKey);
                stored.Vision.ApiKey = Encode(stored.Vision.ApiKey);
                AtomicWrite("settings.json", json.Serialize(stored));
            }
        }

        public void SaveRecords()
        {
            lock (sync) AtomicWrite("records.json", Serializer().Serialize(new RecordFile { Sessions = Sessions, Practice = Practice }));
        }

        private void AtomicWrite(string name, string text)
        {
            string path = Path.Combine(DataDirectory, name);
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (FileStream stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(text); writer.Flush(); stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak", true);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public string SaveScreenshot(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) throw new ArgumentException("截图为空。");
            string directory = Path.Combine(DataDirectory, "captures");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, DateTime.Now.ToString("yyyyMMdd-HHmmss-") + Guid.NewGuid().ToString("N") + ".png");
            File.WriteAllBytes(path, bytes);
            return path;
        }
    }
}
