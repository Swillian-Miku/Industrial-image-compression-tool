using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ImageCompressor
{
    public partial class MainForm : Form
    {
        private string _sourcePath = string.Empty;
        private string _targetPath = string.Empty;
        private int _quality = 40;
        private bool _isProcessing = false;
        private CancellationTokenSource _cancellationTokenSource;
        private readonly object _lockObj = new object();
        private List<string> _logMessages = new List<string>();

        public MainForm()
        {
            InitializeComponent();
            LoadSettingsAsync();
        }

        private async void LoadSettingsAsync()
        {
            await Task.Run(() =>
            {
                try
                {
                    var settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ImageCompressor", "settings.json");
                    if (File.Exists(settingsPath))
                    {
                        var content = File.ReadAllText(settingsPath);
                        if (!string.IsNullOrEmpty(content))
                        {
                            var lines = content.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
                            foreach (var line in lines)
                            {
                                if (line.StartsWith("SourcePath:"))
                                    _sourcePath = line.Substring("SourcePath:".Length).Trim();
                                else if (line.StartsWith("TargetPath:"))
                                    _targetPath = line.Substring("TargetPath:".Length).Trim();
                                else if (line.StartsWith("Quality:"))
                                    int.TryParse(line.Substring("Quality:".Length).Trim(), out _quality);
                            }
                        }
                    }
                }
                catch
                {
                }
            });

            txtSourcePath.Text = _sourcePath;
            txtTargetPath.Text = _targetPath;
            qualitySlider.Value = _quality;
            lblQuality.Text = $"压缩质量: {_quality}%";
        }

        private void SaveSettings()
        {
            try
            {
                var settingsDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ImageCompressor");
                if (!Directory.Exists(settingsDir))
                    Directory.CreateDirectory(settingsDir);
                var settingsPath = Path.Combine(settingsDir, "settings.json");
                var content = $"SourcePath:{_sourcePath}{Environment.NewLine}TargetPath:{_targetPath}{Environment.NewLine}Quality:{_quality}";
                File.WriteAllText(settingsPath, content);
            }
            catch
            {
            }
        }

        private void btnSourcePath_Click(object sender, EventArgs e)
        {
            try
            {
                using (var dialog = new FolderBrowserDialog())
                {
                    if (!string.IsNullOrEmpty(_sourcePath) && Directory.Exists(_sourcePath))
                        dialog.SelectedPath = _sourcePath;
                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        _sourcePath = dialog.SelectedPath;
                        txtSourcePath.Text = _sourcePath;
                        SaveSettings();
                    }
                }
            }
            catch (Exception ex)
            {
                AddLog($"选择源路径失败: {ex.Message}");
            }
        }

        private void btnTargetPath_Click(object sender, EventArgs e)
        {
            try
            {
                using (var dialog = new FolderBrowserDialog())
                {
                    if (!string.IsNullOrEmpty(_targetPath) && Directory.Exists(_targetPath))
                        dialog.SelectedPath = _targetPath;
                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        _targetPath = dialog.SelectedPath;
                        txtTargetPath.Text = _targetPath;
                        SaveSettings();
                    }
                }
            }
            catch (Exception ex)
            {
                AddLog($"选择目标路径失败: {ex.Message}");
            }
        }

        private void qualitySlider_ValueChanged(object sender, EventArgs e)
        {
            _quality = qualitySlider.Value;
            lblQuality.Text = $"压缩质量: {_quality}%";
            SaveSettings();
        }

        private async void btnStart_Click(object sender, EventArgs e)
        {
            if (_isProcessing)
                return;

            if (string.IsNullOrEmpty(_sourcePath) || !Directory.Exists(_sourcePath))
            {
                MessageBox.Show("请选择有效的源文件夹", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (string.IsNullOrEmpty(_targetPath) || !Directory.Exists(_targetPath))
            {
                MessageBox.Show("请选择有效的目标文件夹", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _isProcessing = true;
            btnStart.Enabled = false;
            btnCancel.Enabled = true;
            btnRecovery.Enabled = false;
            btnSourcePath.Enabled = false;
            btnTargetPath.Enabled = false;
            qualitySlider.Enabled = false;
            progressBar.Value = 0;
            progressBar.Visible = true;
            lblProgress.Text = "准备处理...";
            _logMessages.Clear();
            txtLog.Clear();

            _cancellationTokenSource = new CancellationTokenSource();

            try
            {
                await Task.Run(() => ProcessImages(_cancellationTokenSource.Token), _cancellationTokenSource.Token);
                if (!_cancellationTokenSource.Token.IsCancellationRequested)
                {
                    lblProgress.Text = "处理完成";
                    AddLog("所有图片压缩完成");
                }
            }
            catch (OperationCanceledException)
            {
                lblProgress.Text = "已取消";
                AddLog("用户取消了压缩操作");
            }
            catch (Exception ex)
            {
                lblProgress.Text = "处理失败";
                AddLog($"处理异常: {ex.Message}");
                MessageBox.Show($"处理异常: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _isProcessing = false;
                btnStart.Enabled = true;
                btnCancel.Enabled = false;
                btnRecovery.Enabled = true;
                btnSourcePath.Enabled = true;
                btnTargetPath.Enabled = true;
                qualitySlider.Enabled = true;
            }
        }

        private void ProcessImages(CancellationToken token)
        {
            try
            {
                var imageExtensions = new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tiff", ".tif" };
                var imageFiles = Directory.GetFiles(_sourcePath, "*.*", SearchOption.AllDirectories)
                    .Where(f => imageExtensions.Contains(Path.GetExtension(f).ToLower()))
                    .ToList();

                if (imageFiles.Count == 0)
                {
                    AddLog("未找到任何图片文件");
                    return;
                }

                AddLog($"找到 {imageFiles.Count} 个图片文件");
                int processedCount = 0;

                foreach (var sourceFile in imageFiles)
                {
                    if (token.IsCancellationRequested)
                        throw new OperationCanceledException();

                    try
                    {
                        var fileName = Path.GetFileNameWithoutExtension(sourceFile);
                        var targetFile = Path.Combine(_targetPath, fileName + ".jpg");

                        if (CompressImage(sourceFile, targetFile, _quality))
                        {
                            processedCount++;
                            var progress = (int)((processedCount * 100.0) / imageFiles.Count);
                            UpdateProgress(progress, $"正在处理: {fileName}");
                            AddLog($"压缩成功: {fileName}");
                        }
                        else
                        {
                            AddLog($"压缩失败: {fileName}");
                        }

                        Thread.Sleep(50);
                    }
                    catch (Exception ex)
                    {
                        AddLog($"处理文件异常 {Path.GetFileName(sourceFile)}: {ex.Message}");
                    }
                }

                UpdateProgress(100, "处理完成");
                AddLog($"共处理 {processedCount}/{imageFiles.Count} 个文件");
            }
            catch (Exception ex)
            {
                AddLog($"批量处理异常: {ex.Message}");
                throw;
            }
        }

        private bool CompressImage(string sourcePath, string targetPath, int quality)
        {
            Bitmap bmp = null;
            FileStream fs = null;
            try
            {
                using (var stream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    bmp = new Bitmap(stream);
                }

                var encoder = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders()
                    .FirstOrDefault(c => c.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);

                if (encoder == null)
                    return false;

                var parameters = new System.Drawing.Imaging.EncoderParameters(1);
                parameters.Param[0] = new System.Drawing.Imaging.EncoderParameter(
                    System.Drawing.Imaging.Encoder.Quality, quality);

                fs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None);
                bmp.Save(fs, encoder, parameters);
                fs.Flush();
                fs.Close();
                fs = null;

                bmp.Dispose();
                bmp = null;

                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (bmp != null)
                {
                    try { bmp.Dispose(); } catch { }
                }
                if (fs != null)
                {
                    try { fs.Close(); fs.Dispose(); } catch { }
                }
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }

        private void UpdateProgress(int value, string text)
        {
            if (progressBar.InvokeRequired)
            {
                progressBar.Invoke(new Action<int, string>(UpdateProgress), value, text);
                return;
            }
            progressBar.Value = value;
            lblProgress.Text = text;
        }

        private void AddLog(string message)
        {
            lock (_lockObj)
            {
                var log = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}";
                _logMessages.Add(log);

                if (txtLog.InvokeRequired)
                {
                    txtLog.Invoke(new Action(() =>
                    {
                        txtLog.AppendText(log + Environment.NewLine);
                        txtLog.ScrollToCaret();
                    }));
                }
                else
                {
                    txtLog.AppendText(log + Environment.NewLine);
                    txtLog.ScrollToCaret();
                }
            }
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            if (_cancellationTokenSource != null && !_cancellationTokenSource.Token.IsCancellationRequested)
            {
                _cancellationTokenSource.Cancel();
                lblProgress.Text = "正在取消...";
            }
        }

        private void btnRecovery_Click(object sender, EventArgs e)
        {
            try
            {
                _isProcessing = false;
                if (_cancellationTokenSource != null)
                {
                    _cancellationTokenSource.Cancel();
                    _cancellationTokenSource.Dispose();
                    _cancellationTokenSource = null;
                }

                progressBar.Value = 0;
                lblProgress.Text = "就绪";
                txtLog.Clear();
                _logMessages.Clear();

                btnStart.Enabled = true;
                btnCancel.Enabled = false;
                btnSourcePath.Enabled = true;
                btnTargetPath.Enabled = true;
                qualitySlider.Enabled = true;

                AddLog("系统已恢复");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"恢复失败: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btnSaveLog_Click(object sender, EventArgs e)
        {
            try
            {
                using (var dialog = new SaveFileDialog())
                {
                    dialog.Filter = "日志文件|*.txt";
                    dialog.FileName = $"压缩日志_{DateTime.Now:yyyyMMdd_HHmmss}.txt";
                    if (dialog.ShowDialog() == DialogResult.OK)
                    {
                        lock (_lockObj)
                        {
                            File.WriteAllLines(dialog.FileName, _logMessages);
                        }
                        AddLog("日志已保存");
                    }
                }
            }
            catch (Exception ex)
            {
                AddLog($"保存日志失败: {ex.Message}");
            }
        }

        private void btnClearLog_Click(object sender, EventArgs e)
        {
            lock (_lockObj)
            {
                txtLog.Clear();
                _logMessages.Clear();
            }
            AddLog("日志已清空");
        }

        private void InitializeComponent()
        {
            this.SuspendLayout();

            this.Text = "工业图像压缩工具";
            this.Size = new Size(800, 600);
            this.MinimumSize = new Size(600, 450);
            this.BackColor = Color.FromArgb(30, 30, 30);
            this.ForeColor = Color.LightGray;

            var font = new Font("Microsoft YaHei", 9F);
            var labelFont = new Font("Microsoft YaHei", 10F, FontStyle.Bold);

            var lblTitle = new Label();
            lblTitle.Text = "工业图像压缩系统";
            lblTitle.Font = new Font("Microsoft YaHei", 16F, FontStyle.Bold);
            lblTitle.ForeColor = Color.Lime;
            lblTitle.Location = new Point(20, 15);
            lblTitle.Size = new Size(300, 35);
            this.Controls.Add(lblTitle);

            var lblSource = new Label();
            lblSource.Text = "源文件夹:";
            lblSource.Font = labelFont;
            lblSource.Location = new Point(20, 65);
            lblSource.Size = new Size(100, 25);
            this.Controls.Add(lblSource);

            txtSourcePath = new TextBox();
            txtSourcePath.Font = font;
            txtSourcePath.Location = new Point(120, 65);
            txtSourcePath.Size = new Size(500, 25);
            txtSourcePath.BackColor = Color.FromArgb(45, 45, 45);
            txtSourcePath.ForeColor = Color.LightGray;
            txtSourcePath.BorderStyle = BorderStyle.FixedSingle;
            this.Controls.Add(txtSourcePath);

            btnSourcePath = new Button();
            btnSourcePath.Text = "浏览";
            btnSourcePath.Font = font;
            btnSourcePath.Location = new Point(630, 65);
            btnSourcePath.Size = new Size(75, 25);
            btnSourcePath.BackColor = Color.FromArgb(60, 60, 60);
            btnSourcePath.ForeColor = Color.LightGray;
            btnSourcePath.FlatStyle = FlatStyle.Flat;
            btnSourcePath.Click += btnSourcePath_Click;
            this.Controls.Add(btnSourcePath);

            var lblTarget = new Label();
            lblTarget.Text = "目标文件夹:";
            lblTarget.Font = labelFont;
            lblTarget.Location = new Point(20, 100);
            lblTarget.Size = new Size(100, 25);
            this.Controls.Add(lblTarget);

            txtTargetPath = new TextBox();
            txtTargetPath.Font = font;
            txtTargetPath.Location = new Point(120, 100);
            txtTargetPath.Size = new Size(500, 25);
            txtTargetPath.BackColor = Color.FromArgb(45, 45, 45);
            txtTargetPath.ForeColor = Color.LightGray;
            txtTargetPath.BorderStyle = BorderStyle.FixedSingle;
            this.Controls.Add(txtTargetPath);

            btnTargetPath = new Button();
            btnTargetPath.Text = "浏览";
            btnTargetPath.Font = font;
            btnTargetPath.Location = new Point(630, 100);
            btnTargetPath.Size = new Size(75, 25);
            btnTargetPath.BackColor = Color.FromArgb(60, 60, 60);
            btnTargetPath.ForeColor = Color.LightGray;
            btnTargetPath.FlatStyle = FlatStyle.Flat;
            btnTargetPath.Click += btnTargetPath_Click;
            this.Controls.Add(btnTargetPath);

            var lblQualityTitle = new Label();
            lblQualityTitle.Text = "压缩质量:";
            lblQualityTitle.Font = labelFont;
            lblQualityTitle.Location = new Point(20, 135);
            lblQualityTitle.Size = new Size(100, 25);
            this.Controls.Add(lblQualityTitle);

            qualitySlider = new TrackBar();
            qualitySlider.Minimum = 30;
            qualitySlider.Maximum = 50;
            qualitySlider.Value = 40;
            qualitySlider.Location = new Point(120, 135);
            qualitySlider.Size = new Size(300, 45);
            qualitySlider.BackColor = Color.FromArgb(30, 30, 30);
            qualitySlider.ForeColor = Color.Lime;
            qualitySlider.TickStyle = TickStyle.BottomRight;
            qualitySlider.ValueChanged += qualitySlider_ValueChanged;
            this.Controls.Add(qualitySlider);

            lblQuality = new Label();
            lblQuality.Text = "压缩质量: 40%";
            lblQuality.Font = font;
            lblQuality.Location = new Point(430, 140);
            lblQuality.Size = new Size(120, 20);
            lblQuality.ForeColor = Color.Lime;
            this.Controls.Add(lblQuality);

            btnStart = new Button();
            btnStart.Text = "开始压缩";
            btnStart.Font = new Font("Microsoft YaHei", 11F, FontStyle.Bold);
            btnStart.Location = new Point(20, 190);
            btnStart.Size = new Size(120, 40);
            btnStart.BackColor = Color.FromArgb(0, 128, 0);
            btnStart.ForeColor = Color.White;
            btnStart.FlatStyle = FlatStyle.Flat;
            btnStart.Click += btnStart_Click;
            this.Controls.Add(btnStart);

            btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.Font = new Font("Microsoft YaHei", 11F, FontStyle.Bold);
            btnCancel.Location = new Point(150, 190);
            btnCancel.Size = new Size(120, 40);
            btnCancel.BackColor = Color.FromArgb(128, 0, 0);
            btnCancel.ForeColor = Color.White;
            btnCancel.FlatStyle = FlatStyle.Flat;
            btnCancel.Enabled = false;
            btnCancel.Click += btnCancel_Click;
            this.Controls.Add(btnCancel);

            btnRecovery = new Button();
            btnRecovery.Text = "恢复";
            btnRecovery.Font = new Font("Microsoft YaHei", 11F, FontStyle.Bold);
            btnRecovery.Location = new Point(280, 190);
            btnRecovery.Size = new Size(120, 40);
            btnRecovery.BackColor = Color.FromArgb(255, 165, 0);
            btnRecovery.ForeColor = Color.White;
            btnRecovery.FlatStyle = FlatStyle.Flat;
            btnRecovery.Click += btnRecovery_Click;
            this.Controls.Add(btnRecovery);

            lblProgress = new Label();
            lblProgress.Text = "就绪";
            lblProgress.Font = font;
            lblProgress.Location = new Point(20, 245);
            lblProgress.Size = new Size(200, 20);
            lblProgress.ForeColor = Color.Lime;
            this.Controls.Add(lblProgress);

            progressBar = new ProgressBar();
            progressBar.Location = new Point(20, 270);
            progressBar.Size = new Size(750, 30);
            progressBar.Style = ProgressBarStyle.Blocks;
            progressBar.ForeColor = Color.Lime;
            progressBar.BackColor = Color.FromArgb(45, 45, 45);
            progressBar.Visible = false;
            this.Controls.Add(progressBar);

            var lblLog = new Label();
            lblLog.Text = "处理日志:";
            lblLog.Font = labelFont;
            lblLog.Location = new Point(20, 315);
            lblLog.Size = new Size(100, 25);
            this.Controls.Add(lblLog);

            txtLog = new TextBox();
            txtLog.Font = new Font("Consolas", 8F);
            txtLog.Location = new Point(20, 345);
            txtLog.Size = new Size(750, 180);
            txtLog.BackColor = Color.FromArgb(20, 20, 20);
            txtLog.ForeColor = Color.LightGreen;
            txtLog.BorderStyle = BorderStyle.FixedSingle;
            txtLog.ReadOnly = true;
            txtLog.Multiline = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            this.Controls.Add(txtLog);

            btnSaveLog = new Button();
            btnSaveLog.Text = "保存日志";
            btnSaveLog.Font = font;
            btnSaveLog.Location = new Point(680, 245);
            btnSaveLog.Size = new Size(90, 25);
            btnSaveLog.BackColor = Color.FromArgb(60, 60, 60);
            btnSaveLog.ForeColor = Color.LightGray;
            btnSaveLog.FlatStyle = FlatStyle.Flat;
            btnSaveLog.Click += btnSaveLog_Click;
            this.Controls.Add(btnSaveLog);

            btnClearLog = new Button();
            btnClearLog.Text = "清空日志";
            btnClearLog.Font = font;
            btnClearLog.Location = new Point(580, 245);
            btnClearLog.Size = new Size(90, 25);
            btnClearLog.BackColor = Color.FromArgb(60, 60, 60);
            btnClearLog.ForeColor = Color.LightGray;
            btnClearLog.FlatStyle = FlatStyle.Flat;
            btnClearLog.Click += btnClearLog_Click;
            this.Controls.Add(btnClearLog);

            this.ResumeLayout(false);
            this.PerformLayout();
        }

        private TextBox txtSourcePath;
        private TextBox txtTargetPath;
        private TrackBar qualitySlider;
        private Label lblQuality;
        private Button btnSourcePath;
        private Button btnTargetPath;
        private Button btnStart;
        private Button btnCancel;
        private Button btnRecovery;
        private ProgressBar progressBar;
        private Label lblProgress;
        private TextBox txtLog;
        private Button btnSaveLog;
        private Button btnClearLog;
    }
}