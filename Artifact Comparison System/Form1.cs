using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Artifact_Comparison_System
{
    public partial class Form1 : Form
    {
        // Renamed these to avoid conflicts with existing Designer-generated variables
        private DataGridView _dgvResults;
        private ProgressBar _scanProgress;
        private Button _btnCompare;
        private Label _lblStatus;

        private string _pathA;
        private string _pathB;

        public Form1()
        {
            InitializeComponent();
            SetupComparisonUI(); // Build the UI elements manually
        }

        private void SetupComparisonUI()
        {
            this.Size = new Size(950, 600);
            this.Text = "Advanced Build Artifact Comparator";

            // Layout Panels
            var topPanel = new Panel { Dock = DockStyle.Top, Height = 60, Padding = new Padding(10) };
            var bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(5) };

            // UI Controls
            _btnCompare = new Button { Text = "Start Comparison", Dock = DockStyle.Right, Width = 150, BackColor = Color.AliceBlue };
            _btnCompare.Click += ButtonCompare_Click;

            _scanProgress = new ProgressBar { Dock = DockStyle.Fill, Visible = false };
            _lblStatus = new Label { Dock = DockStyle.Left, AutoSize = true, Text = "Ready", Font = new Font("Segoe UI", 9, FontStyle.Bold) };

            _dgvResults = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                BackgroundColor = Color.White,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect
            };

            // Assemble UI
            topPanel.Controls.Add(_btnCompare);
            bottomPanel.Controls.Add(_scanProgress);
            bottomPanel.Controls.Add(_lblStatus);

            this.Controls.Add(_dgvResults);
            this.Controls.Add(bottomPanel);
            this.Controls.Add(topPanel);

            _dgvResults.BringToFront();
        }

        private string ComputeHash(string filePath)
        {
            try
            {
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(filePath))
                {
                    return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLower();
                }
            }
            catch { return "ERR_LOCKED"; }
        }

        private async Task<Dictionary<string, ArtifactInfo>> ScanProjectAsync(string rootPath, IProgress<int> progress)
        {
            return await Task.Run(() =>
            {
                var artifacts = new Dictionary<string, ArtifactInfo>(StringComparer.OrdinalIgnoreCase);
                if (!Directory.Exists(rootPath)) return artifacts;

                var files = Directory.GetFiles(rootPath, "*.*", SearchOption.AllDirectories)
                    .Where(f => f.EndsWith(".dll") || f.EndsWith(".exe") || f.EndsWith(".config"))
                    .ToList();

                int total = files.Count;
                for (int i = 0; i < total; i++)
                {
                    string file = files[i];
                    progress?.Report(((i + 1) * 100) / total);

                    try
                    {
                        var info = new FileInfo(file);
                        var relPath = file.Substring(rootPath.Length).TrimStart('\\');
                        var ver = FileVersionInfo.GetVersionInfo(file);

                        artifacts[relPath] = new ArtifactInfo
                        {
                            FileName = info.Name,
                            RelativePath = relPath,
                            FullPath = file,
                            Version = ver.FileVersion ?? "0.0.0.0",
                            Size = info.Length,
                            Hash = ComputeHash(file)
                        };
                    }
                    catch (UnauthorizedAccessException) { }
                    catch (IOException) { }
                }
                return artifacts;
            });
        }

        private async void ButtonCompare_Click(object sender, EventArgs e)
        {
            _pathA = SelectFolder("Select Source Build (A)");
            if (string.IsNullOrEmpty(_pathA)) return;

            _pathB = SelectFolder("Select Target Build (B)");
            if (string.IsNullOrEmpty(_pathB)) return;

            // Reset UI State
            _btnCompare.Enabled = false;
            _scanProgress.Visible = true;
            _scanProgress.Value = 0;
            _dgvResults.DataSource = null;

            try
            {
                var progressReporter = new Progress<int>(v => _scanProgress.Value = v);

                _lblStatus.Text = "Scanning Build A...";
                var buildA = await ScanProjectAsync(_pathA, progressReporter);

                _lblStatus.Text = "Scanning Build B...";
                var buildB = await ScanProjectAsync(_pathB, progressReporter);

                _lblStatus.Text = "Running Comparison Engine...";
                var table = await Task.Run(() => GenerateDiffTable(buildA, buildB));

                _dgvResults.DataSource = table;
                ColorCodeGrid();
                _lblStatus.Text = $"Comparison Complete. Differences found: {table.Rows.Count}";
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error during comparison: " + ex.Message);
            }
            finally
            {
                _btnCompare.Enabled = true;
                _scanProgress.Visible = false;
            }
        }

        private DataTable GenerateDiffTable(Dictionary<string, ArtifactInfo> a, Dictionary<string, ArtifactInfo> b)
        {
            var table = new DataTable();
            table.Columns.Add("Status");
            table.Columns.Add("File Name");
            table.Columns.Add("Relative Path");
            table.Columns.Add("Version (A -> B)");

            var allPaths = a.Keys.Union(b.Keys).OrderBy(p => p);

            foreach (var path in allPaths)
            {
                bool inA = a.TryGetValue(path, out var itemA);
                bool inB = b.TryGetValue(path, out var itemB);

                if (inA && !inB)
                    table.Rows.Add("MISSING IN B", itemA.FileName, path, $"{itemA.Version} -> N/A");
                else if (!inA && inB)
                    table.Rows.Add("NEW IN B", itemB.FileName, path, $"N/A -> {itemB.Version}");
                else if (itemA.Hash != itemB.Hash)
                    table.Rows.Add("MODIFIED", itemA.FileName, path, $"{itemA.Version} -> {itemB.Version}");
            }
            return table;
        }

        private void ColorCodeGrid()
        {
            foreach (DataGridViewRow row in _dgvResults.Rows)
            {
                string status = row.Cells["Status"].Value.ToString();
                if (status.Contains("MISSING")) row.DefaultCellStyle.BackColor = Color.MistyRose;
                else if (status.Contains("NEW")) row.DefaultCellStyle.BackColor = Color.LightGreen;
                else if (status.Contains("MODIFIED")) row.DefaultCellStyle.BackColor = Color.LightYellow;
            }
        }

        private string SelectFolder(string title)
        {
            using (var fbd = new FolderBrowserDialog { Description = title })
            {
                return fbd.ShowDialog() == DialogResult.OK ? fbd.SelectedPath : null;
            }
        }
    }

    public class ArtifactInfo
    {
        public string FileName { get; set; }
        public string RelativePath { get; set; }
        public string FullPath { get; set; }
        public string Version { get; set; }
        public long Size { get; set; }
        public string Hash { get; set; }
    }
}