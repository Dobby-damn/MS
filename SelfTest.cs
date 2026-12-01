using System;
using System.IO;
using System.Text;
namespace InterviewCorgi
{
    public static class SelfTest
    {
        public static void Run()
        {
            var dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"verification");Directory.CreateDirectory(dir);
            try{File.WriteAllText(Path.Combine(dir,"self-test.txt"),BackendSelfTest.Run()+Environment.NewLine+ImprovementSelfTest.Run()+Environment.NewLine+InputSelfTest.Run()+Environment.NewLine+InterviewSelfTest.Run(),Encoding.UTF8);Environment.ExitCode=0;}
            catch(Exception e){File.WriteAllText(Path.Combine(dir,"self-test.txt"),e.ToString(),Encoding.UTF8);Environment.ExitCode=1;}
        }
    }
}
