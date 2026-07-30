using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using static System.Net.Mime.MediaTypeNames;

namespace SnippingToolOcr
{
    public class Ocr
    {
        public bool IsAvailable { get; private set; } = false;

        private string InstallPath { get; set; }
        private long Context { get; set; }
        private void Initialize()
        {
            // Check for the existence of Snipping Tool
            if (!IsSnippingToolExist())
            {
                throw new Exception("Snipping Tool is not installed.");
            }


            // Copy DLLs from WindowsApps to local directory to avoid access denied errors
            string localDllPath = AppDomain.CurrentDomain.BaseDirectory;
            if (!CopyDllsToLocalDirectory(InstallPath, localDllPath))
            {
                throw new Exception($"Failed to copy DLLs from {InstallPath} to {localDllPath}");
            }

            // Initialize context
            try
            {
                long res = NativeMethods.CreateOcrInitOptions(out long ctx);
                if (res != 0)
                {
                    throw new Exception("Failed to create OCR init options.");
                }
                Context = ctx;

                // Disable model delay load
                res = NativeMethods.OcrInitOptionsSetUseModelDelayLoad(ctx, 0);
                if (res != 0)
                {
                    throw new Exception("Failed to set model delay load.");
                }

                IsAvailable = true;
            }
            catch (System.DllNotFoundException)
            {
                throw new Exception($"Failed to load DLLs from {localDllPath}. Ensure oneocr.dll, onnxruntime.dll and oneocr.onemodel are available.");
            }

        }
        private string FindSnippingToolPath()
        {
            // Snipping Tool is installed under the name Microsoft.ScreenSketch
            string psCommand = $"(Get-AppxPackage -Name Microsoft.ScreenSketch).InstallLocation + '\\' + (Get-AppxPackage -Name Microsoft.ScreenSketch).AppInstallPath";
            var psi = new ProcessStartInfo()
            {
                FileName = "powershell",
                Arguments = $"-Command \"{psCommand}\"",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using (var process = Process.Start(psi))
            {
                using (var reader = process.StandardOutput)
                {
                    string result = reader.ReadToEnd().Trim();
                    if (string.IsNullOrEmpty(result))
                    {
                        return string.Empty;
                    }
                    return result + "SnippingTool\\";
                }
            }
        }
        private bool IsSnippingToolExist()
        {
            string path = FindSnippingToolPath();
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            InstallPath = path;
            string oneocrPath = path + "oneocr.dll";
            return File.Exists(oneocrPath);
        }

        private bool CopyDllsToLocalDirectory(string sourcePath, string destPath)
        {
            try
            {
                Directory.CreateDirectory(destPath);

                string[] requiredFiles = { "oneocr.dll", "onnxruntime.dll", "oneocr.onemodel" };
                //requiredFiles = Directory.EnumerateFiles(sourcePath).ToArray();

                foreach (var file in requiredFiles)
                {
                    var fileName = Path.GetFileName(file);
                    string sourceFile = Path.Combine(sourcePath, fileName);
                    string destFile = Path.Combine(destPath, fileName);

                    if (!File.Exists(sourceFile))
                    {
                        throw new Exception($"Required file not found: {sourceFile}");
                    }

                    // Copy only if file doesn't exist or is older
                    if (!File.Exists(destFile) || File.GetLastWriteTime(sourceFile) > File.GetLastWriteTime(destFile))
                    {
                        File.Copy(sourceFile, destFile, true);
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                throw new Exception($"Error copying DLLs: {ex.Message}");
            }
        }

        public Ocr()
        {
            Initialize();
        }

        private Line[] RunOcr(Img img)
        {
            // Model key and path
            string key = "kj)TGtrK>f]b[Piow.gU+nC@s\"\"\"\"\"\"4";
            string modelPath = "oneocr.onemodel";

            var ctx = Context;

            // Create OCR pipeline
            long res = NativeMethods.CreateOcrPipeline(modelPath, key, ctx, out long pipeline);
            if (res != 0)
            {
                throw new Exception("Failed to create OCR pipeline. Error code: " + res);
            }

            // Set process options
            res = NativeMethods.CreateOcrProcessOptions(out long opt);
            if (res != 0)
            {
                throw new Exception("Failed to create OCR process options.");
            }

            res = NativeMethods.OcrProcessOptionsSetMaxRecognitionLineCount(opt, 1000);
            if (res != 0)
            {
                throw new Exception("Failed to set max recognition line count.");
            }
            // Run OCR pipeline
            res = NativeMethods.RunOcrPipeline(pipeline, ref img, opt, out long instance);
            if (res != 0)
            {
                throw new Exception("Failed to run OCR pipeline. Error code: " + res);
            }

            // Get the number of recognized lines
            res = NativeMethods.GetOcrLineCount(instance, out long lineCount);
            if (res != 0)
            {
                throw new Exception("Failed to get OCR line count.");
            }

            List<Line> lines = new List<Line>();

            // Get the content of each line
            for (long i = 0; i < lineCount; i++)
            {
                res = NativeMethods.GetOcrLine(instance, i, out long line);
                if (res != 0 || line == 0)
                {
                    continue;
                }

                res = NativeMethods.GetOcrLineContent(line, out IntPtr lineContentPtr);
                if (res != 0)
                {
                    continue;
                }

                string lineContent = PtrToStringUTF8(lineContentPtr);

                // Get the pointer to the bounding box
                res = NativeMethods.GetOcrLineBoundingBox(line, out IntPtr boundingBoxPtr);
                if (res == 0)
                {
                    // Map the pointer to the structure
                    BoundingBox boundingBox = Marshal.PtrToStructure<BoundingBox>(boundingBoxPtr);

                    Line data = new Line
                    {
                        Text = lineContent,
                        X1 = boundingBox.x1,
                        Y1 = boundingBox.y1,
                        X2 = boundingBox.x2,
                        Y2 = boundingBox.y2,
                        X3 = boundingBox.x3,
                        Y3 = boundingBox.y3,
                        X4 = boundingBox.x4,
                        Y4 = boundingBox.y4
                    };

                    res = NativeMethods.GetOcrLineWordCount(line, out long wordCount);
                    if (res != 0)
                    {
                        throw new Exception("Failed to get OCR word count.");
                    }
                    List<Word> words = new List<Word>();
                    for (long j = 0; j < wordCount; j++)
                    {
                        res = NativeMethods.GetOcrWord(line, j, out long word);
                        if (res != 0 || word == 0)
                        {
                            continue;
                        }

                        res = NativeMethods.GetOcrWordContent(word, out IntPtr wordContentPtr);
                        if (res != 0)
                        {
                            continue;
                        }

                        string wordContent = PtrToStringUTF8(wordContentPtr);

                        // Get the pointer to the bounding box
                        res = NativeMethods.GetOcrWordBoundingBox(word, out IntPtr wordBoundingBoxPtr);
                        if (res == 0)
                        {
                            // Map the pointer to the structure
                            BoundingBox wordBoundingBox = Marshal.PtrToStructure<BoundingBox>(wordBoundingBoxPtr);
                            Word w = new Word
                            {
                                Text = wordContent,
                                X1 = wordBoundingBox.x1,
                                Y1 = wordBoundingBox.y1,
                                X2 = wordBoundingBox.x2,
                                Y2 = wordBoundingBox.y2,
                                X3 = wordBoundingBox.x3,
                                Y3 = wordBoundingBox.y3,
                                X4 = wordBoundingBox.x4,
                                Y4 = wordBoundingBox.y4
                            };
                            words.Add(w);
                        }
                        else
                        {
                            throw new Exception("Failed to get bounding box.");

                        }
                    }
                    data.Words = words.ToArray();
                    lines.Add(data);

                }
                else
                {
                    throw new Exception("Failed to get bounding box.");

                }
            }
            return lines.ToArray();
        }
        private string PtrToStringUTF8(IntPtr ptr)
        {
            if (ptr == IntPtr.Zero)
                return null;

            // Get the length of the string (read until null terminator)
            int length = 0;
            while (Marshal.ReadByte(ptr, length) != 0)
            {
                length++;
            }

            // Create a byte array and copy data from the pointer
            byte[] buffer = new byte[length];
            Marshal.Copy(ptr, buffer, 0, length);

            // Decode with UTF-8 encoding
            return Encoding.UTF8.GetString(buffer);
        }
        public Line[] ConvertToText(string imageFileName)
        {
            if (!IsAvailable)
            {
                throw new Exception("OCR is not available.");
            }

            // Load the image
            Bitmap img;
            try
            {
                img = new Bitmap(imageFileName);
            }
            catch (Exception)
            {
                throw new Exception("Can't read image!");
            }

            // Convert the image format to BGRA
            try
            {
                using (Bitmap imgRgba = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(imgRgba))
                    {
                        g.DrawImage(img, 0, 0);
                    }

                    int rows = imgRgba.Height;
                    int cols = imgRgba.Width;
                    int step = System.Drawing.Image.GetPixelFormatSize(imgRgba.PixelFormat) / 8 * cols;

                    // Get pixel data
                    BitmapData bitmapData = imgRgba.LockBits(new Rectangle(0, 0, imgRgba.Width, imgRgba.Height), ImageLockMode.ReadOnly, imgRgba.PixelFormat);
                    IntPtr dataPtr = bitmapData.Scan0;

                    // Create an instance of the Img structure
                    Img formattedImage = new Img
                    {
                        t = 3,
                        col = cols,
                        row = rows,
                        _unk = 0,
                        step = step,
                        data_ptr = dataPtr
                    };

                    // Execute OCR processing
                    Line[] result = RunOcr(formattedImage);

                    imgRgba.UnlockBits(bitmapData);
                    return result;
                }
            }
            finally
            {
                img.Dispose();
            }
        }

        public Line[] DataUrlToText(string dataUrl)
        {
            if (!IsAvailable)
            {
                throw new Exception("OCR is not available.");
            }

            // Load the image
            Bitmap img;

            try
            {
                string base64Data = dataUrl.Substring(dataUrl.IndexOf(',') + 1);

                // Convert BASE64 string to byte array
                byte[] imageBytes = Convert.FromBase64String(base64Data);

                using (MemoryStream ms = new MemoryStream(imageBytes))
                {
                    img = new Bitmap(ms);
                }
            }
            catch (Exception)
            {
                throw new Exception("Can't read image!");
            }

            // Convert the image format to BGRA
            try
            {
                int padding = 50;

                using (Bitmap imgRgba = new Bitmap(img.Width + padding * 2, img.Height + padding * 2, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(imgRgba))
                    {
                        g.Clear(Color.White);
                        g.DrawImage(img, padding, padding);
                    }
                    imgRgba.Save("test-decode.png");
                    int rows = imgRgba.Height;
                    int cols = imgRgba.Width;
                    int step = System.Drawing.Image.GetPixelFormatSize(imgRgba.PixelFormat) / 8 * cols;

                    // Get pixel data
                    BitmapData bitmapData = imgRgba.LockBits(new Rectangle(0, 0, imgRgba.Width, imgRgba.Height), ImageLockMode.ReadOnly, imgRgba.PixelFormat);
                    IntPtr dataPtr = bitmapData.Scan0;

                    // Create an instance of the Img structure
                    Img formattedImage = new Img
                    {
                        t = 3,
                        col = cols,
                        row = rows,
                        _unk = 0,
                        step = step,
                        data_ptr = dataPtr
                    };

                    // Execute OCR processing
                    Line[] result = RunOcr(formattedImage);

                    imgRgba.UnlockBits(bitmapData);
                    return result;
                }
            }
            finally
            {
                img.Dispose();
            }
        }
    }
}
