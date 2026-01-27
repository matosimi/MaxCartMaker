using System.Text;
using System.Text.RegularExpressions;

namespace MatoSimiMaxCartMaker;

/// <summary>
/// AtariMax 8Mbit MaxFlash Cartridge Generator
/// Generates .car cartridge files from .xex binaries and .bnk bank files
/// </summary>
class Program
{
    // Constants
    private const int CART_SIZE = 1024 * 1024;  // 1MB
    private const int BANK_SIZE = 8 * 1024;      // 8KB
    private const int NUM_BANKS = CART_SIZE / BANK_SIZE;  // 128 banks
    
    // CART header format:
    // Bytes 0-3:   'CART' signature (43 41 52 54)
    // Bytes 4-7:   Cartridge type in MSB format (0000004B = type 75 for AtariMax 8Mbit)
    // Bytes 8-11:  Cartridge checksum in MSB format (calculated from ROM data)
    // Bytes 12-15: Unused (00000000)
    private static readonly byte[] HEADER_TEMPLATE = Convert.FromHexString("434152540000004B0000000000000000");

    private static Logger? _logger;

    static void Main(string[] args)
    {
        // Check command line arguments
        if (args.Length != 1)
        {
            Console.WriteLine("AtariMax 8Mbit MaxFlash Cartridge Maker");
            Console.WriteLine("Usage: MatoSimiMaxCartMaker <input_file.xex>");
            Environment.Exit(1);
        }

        string xexPath = args[0];

        // Validate input file
        if (!File.Exists(xexPath))
        {
            Console.WriteLine($"Error: Input file not found: {xexPath}");
            Environment.Exit(1);
        }

        var xexFileInfo = new FileInfo(xexPath);
        
        // Initialize logger
        string logPath = Path.Combine(xexFileInfo.DirectoryName ?? "", "MatoSimiMaxCartMaker.log");
        _logger = new Logger(logPath);

        try
        {
            ProcessCartridge(xexPath, xexFileInfo);
        }
        catch (Exception ex)
        {
            _logger.WriteLine($"Fatal error: {ex.Message}");
            _logger.WriteLine($"Stack trace: {ex.StackTrace}");
            Environment.Exit(1);
        }
        finally
        {
            _logger?.Dispose();
        }
    }

    static void ProcessCartridge(string xexPath, FileInfo xexFileInfo)
    {
        if (!xexFileInfo.Extension.Equals(".xex", StringComparison.OrdinalIgnoreCase))
        {
            _logger!.WriteLine($"Warning: Input file does not have .xex extension: {xexPath}");
        }

        _logger!.WriteLine($"Processing XEX file: {xexFileInfo.Name}");
        _logger.WriteLine($"Working directory: {xexFileInfo.DirectoryName}");

        // Initialize cartridge image (1MB filled with 0xFF)
        byte[] cartImage = new byte[CART_SIZE];
        Array.Fill(cartImage, (byte)0xFF);

        // Track which banks are occupied
        bool[] bankUsage = new bool[NUM_BANKS];
        List<BankEntry>[] bankEntries = new List<BankEntry>[NUM_BANKS];
        for (int i = 0; i < NUM_BANKS; i++)
        {
            bankEntries[i] = new List<BankEntry>();
        }

        // Load bank 00 (loader bank) - mandatory first bank
        string? loaderPath = Path.Combine(xexFileInfo.DirectoryName ?? "", "bank_00.bnk");
        if (!File.Exists(loaderPath))
        {
            _logger.WriteLine($"Error: Loader bank not found: {loaderPath}");
            _logger.WriteLine("Bank 00 (bank_00.bnk) is mandatory and must be present in the same directory as the XEX file");
            Environment.Exit(1);
        }

        _logger.WriteLine($"\nLoading loader bank: {Path.GetFileName(loaderPath)}");
        byte[] loaderData = LoadBankFile(loaderPath, 0);
        Array.Copy(loaderData, 0, cartImage, 0, BANK_SIZE);
        bankUsage[0] = true;
        bankEntries[0].Add(new BankEntry
        {
            FileName = "bank_00.bnk",
            Offset = 0,
            Length = BANK_SIZE,
            Source = "loader"
        });

        // Load XEX file content into sequential banks starting from bank 01
        _logger.WriteLine($"\nLoading XEX content: {xexFileInfo.Name}");
        byte[] xexData = File.ReadAllBytes(xexPath);
        int xexSize = xexData.Length;
        _logger.WriteLine($"XEX file size: {xexSize} bytes ({xexSize / 1024.0:F2} KB)");

        // Calculate how many banks are needed for XEX data
        int xexBanksNeeded = (xexSize + BANK_SIZE - 1) / BANK_SIZE;
        int xexStartBank = 1;  // Start after loader bank
        int xexEndBank = xexStartBank + xexBanksNeeded - 1;

        if (xexEndBank >= NUM_BANKS)
        {
            _logger.WriteLine($"Error: XEX file is too large. It requires {xexBanksNeeded} banks but only {NUM_BANKS - 1} banks are available (after loader)");
            Environment.Exit(1);
        }

        // Fill banks with XEX data
        int xexOffset = 0;
        for (int bankNum = xexStartBank; bankNum <= xexEndBank; bankNum++)
        {
            int bankOffset = bankNum * BANK_SIZE;
            int bytesToCopy = Math.Min(BANK_SIZE, xexSize - xexOffset);

            Array.Copy(xexData, xexOffset, cartImage, bankOffset, bytesToCopy);

            bankUsage[bankNum] = true;
            bankEntries[bankNum].Add(new BankEntry
            {
                FileName = xexFileInfo.Name,
                Offset = 0,
                Length = bytesToCopy,
                Source = "XEX data"
            });

            xexOffset += bytesToCopy;
        }

        _logger.WriteLine($"\nXEX data occupies banks: {xexStartBank:X2} - {xexEndBank:X2}");

        // Check for bank manifest file
        string? xexDirectory = xexFileInfo.DirectoryName;
        if (xexDirectory == null)
        {
            _logger.WriteLine("Error: Cannot determine XEX file directory");
            Environment.Exit(1);
        }

        string manifestPath = Path.Combine(xexDirectory, Path.GetFileNameWithoutExtension(xexPath) + ".banks");
        bool useManifest = File.Exists(manifestPath);

        if (useManifest)
        {
            _logger.WriteLine($"\n*** Using bank manifest file: {Path.GetFileName(manifestPath)} ***");
            ProcessBankManifest(manifestPath, xexDirectory, cartImage, bankUsage, bankEntries);
        }
        else
        {
            _logger.WriteLine($"\n*** Auto-scanning for .bnk files (no manifest file found) ***");
            ProcessBankFiles(xexDirectory, cartImage, bankUsage, bankEntries);
        }

        // Report gaps in occupied banks (entire cartridge already initialized with 0xFF)
        _logger.WriteLine($"\n*** Verifying bank space utilization ***");
        ReportBankGaps(bankUsage, bankEntries);

        // Generate output filename
        string outputPath = Path.ChangeExtension(xexPath, ".car");

        // Calculate checksum of cartridge data
        uint checksum = CalculateChecksum(cartImage);
        _logger.WriteLine($"\nCalculated ROM checksum: 0x{checksum:X8}");

        // Create header with calculated checksum
        byte[] header = new byte[HEADER_TEMPLATE.Length];
        Array.Copy(HEADER_TEMPLATE, header, HEADER_TEMPLATE.Length);
        
        // Insert checksum at bytes 8-11 in MSB (big-endian) format
        header[8] = (byte)((checksum >> 24) & 0xFF);
        header[9] = (byte)((checksum >> 16) & 0xFF);
        header[10] = (byte)((checksum >> 8) & 0xFF);
        header[11] = (byte)(checksum & 0xFF);

        // Write cartridge file with header
        _logger.WriteLine($"\nWriting cartridge file: {Path.GetFileName(outputPath)}");
        try
        {
            using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write);
            fs.Write(header, 0, header.Length);
            fs.Write(cartImage, 0, cartImage.Length);

            _logger.WriteLine($"Successfully created cartridge file: {outputPath}");
            _logger.WriteLine($"Total size: {header.Length + cartImage.Length} bytes (16 byte header + 1MB cartridge)");
        }
        catch (Exception ex)
        {
            _logger.WriteLine($"Error writing output file: {ex.Message}");
            Environment.Exit(1);
        }

        // Summary of bank usage
        _logger.WriteLine("\n" + new string('=', 70));
        _logger.WriteLine("BANK USAGE SUMMARY");
        _logger.WriteLine(new string('=', 70));

        var occupiedBanks = Enumerable.Range(0, NUM_BANKS).Where(i => bankUsage[i]).ToList();
        _logger.WriteLine($"Total banks used: {occupiedBanks.Count} / {NUM_BANKS}");
        _logger.WriteLine($"Free banks: {NUM_BANKS - occupiedBanks.Count}");
        _logger.WriteLine($"Used space: {occupiedBanks.Count * BANK_SIZE / 1024.0:F2} KB / {CART_SIZE / 1024.0:F0} KB");
        _logger.WriteLine();

        // List occupied banks with detailed entries
        foreach (int bankNum in occupiedBanks)
        {
            int startAddr = bankNum * BANK_SIZE;
            int endAddr = (bankNum + 1) * BANK_SIZE - 1;
            _logger.WriteLine($"Bank {bankNum:X2} (ROM: 0x{startAddr:X6}-0x{endAddr:X6}, Atari: $A000-$BFFF):");
            
            foreach (var entry in bankEntries[bankNum])
            {
                int entryStart = startAddr + entry.Offset;
                int entryEnd = entryStart + entry.Length - 1;
                
                // Calculate Atari memory addresses
                int atariStart = 0xA000 + entry.Offset;
                int atariEnd = atariStart + entry.Length - 1;
                
                // Compact single-line output with aligned columns
                _logger.WriteLine($"  [{entry.Source,-10}] {entry.FileName,-30} ROM: 0x{entryStart:X6}-0x{entryEnd:X6}  Bank: 0x{entry.Offset:X4}-0x{entry.Offset + entry.Length - 1:X4}  Atari: ${atariStart:X4}-${atariEnd:X4}  ({entry.Length,5} bytes)");
            }
        }

        _logger.WriteLine("\n" + new string('=', 70));
        _logger.WriteLine("Cartridge generation complete!");
    }

    static void ProcessBankManifest(string manifestPath, string baseDirectory, byte[] cartImage, 
        bool[] bankUsage, List<BankEntry>[] bankEntries)
    {
        var manifest = BankManifest.Load(manifestPath);
        _logger!.WriteLine($"Loaded {manifest.Entries.Count} entries from manifest");
        _logger.WriteLine();

        // Track next available offset in each bank for auto-placement
        int[] nextBankOffset = new int[NUM_BANKS];

        foreach (var entry in manifest.Entries)
        {
            string fullPath = Path.IsPathRooted(entry.FilePath) 
                ? entry.FilePath 
                : Path.Combine(baseDirectory, entry.FilePath);

            if (!File.Exists(fullPath))
            {
                _logger.WriteLine($"Error: File not found: {fullPath}");
                Environment.Exit(1);
            }

            byte[] fileData = File.ReadAllBytes(fullPath);
            int dataLength = entry.Length ?? fileData.Length;
            
            if (dataLength > fileData.Length)
            {
                _logger.WriteLine($"Error: Requested length {dataLength} exceeds file size {fileData.Length} for {entry.FilePath}");
                Environment.Exit(1);
            }

            // Determine offset: use explicit offset or auto-calculate
            int actualOffset;
            if (entry.OffsetSpecified)
            {
                actualOffset = entry.Offset;
                _logger.WriteLine($"Processing: {entry.FilePath}");
                _logger.WriteLine($"  Target bank: {entry.BankNumber:X2}, Offset: 0x{actualOffset:X4} (explicit), Length: {dataLength} bytes");
            }
            else
            {
                // Auto-calculate offset based on next available position in bank
                actualOffset = nextBankOffset[entry.BankNumber];
                _logger.WriteLine($"Processing: {entry.FilePath}");
                _logger.WriteLine($"  Target bank: {entry.BankNumber:X2}, Offset: 0x{actualOffset:X4} (auto), Length: {dataLength} bytes");
            }

            // Check if data fits in single bank
            if (actualOffset + dataLength > BANK_SIZE && !entry.AllowSpan)
            {
                _logger.WriteLine($"Error: File exceeds bank boundary!");
                _logger.WriteLine($"  Bank {entry.BankNumber:X2} offset 0x{actualOffset:X4} + {dataLength} bytes exceeds bank size {BANK_SIZE}");
                _logger.WriteLine($"  Use 'span=yes' in manifest to allow spanning multiple banks");
                Environment.Exit(1);
            }

            // Place data in cartridge (possibly spanning multiple banks)
            int currentBank = entry.BankNumber;
            int currentOffset = actualOffset;
            int dataOffset = 0;

            while (dataOffset < dataLength)
            {
                if (currentBank >= NUM_BANKS)
                {
                    _logger.WriteLine($"Error: Exceeded maximum bank number while placing {entry.FilePath}");
                    Environment.Exit(1);
                }

                // Check for collision (skip bank 00 check if it's the loader)
                if (bankUsage[currentBank] && !(currentBank == 0 && entry.FilePath.Contains("bank_00")))
                {
                    // Check if there's space at the current offset
                    int bankOffset = currentBank * BANK_SIZE + currentOffset;
                    bool hasCollision = false;
                    
                    foreach (var existing in bankEntries[currentBank])
                    {
                        int existingStart = existing.Offset;
                        int existingEnd = existing.Offset + existing.Length;
                        int newStart = currentOffset;
                        int newEnd = Math.Min(currentOffset + (dataLength - dataOffset), BANK_SIZE);
                        
                        if (newStart < existingEnd && newEnd > existingStart)
                        {
                            hasCollision = true;
                            break;
                        }
                    }
                    
                    if (hasCollision)
                    {
                        _logger.WriteLine($"Error: Bank {currentBank:X2} collision at offset 0x{currentOffset:X4}!");
                        _logger.WriteLine($"  Cannot place: {entry.FilePath}");
                        Environment.Exit(1);
                    }
                }

                int bytesToCopy = Math.Min(BANK_SIZE - currentOffset, dataLength - dataOffset);
                int cartOffset = currentBank * BANK_SIZE + currentOffset;
                
                Array.Copy(fileData, dataOffset, cartImage, cartOffset, bytesToCopy);
                
                bankUsage[currentBank] = true;
                bankEntries[currentBank].Add(new BankEntry
                {
                    FileName = Path.GetFileName(entry.FilePath),
                    Offset = currentOffset,
                    Length = bytesToCopy,
                    Source = "manifest"
                });

                _logger.WriteLine($"  -> Placed {bytesToCopy} bytes in bank {currentBank:X2} at offset 0x{currentOffset:X4}");

                // Update next available offset for this bank
                nextBankOffset[currentBank] = Math.Max(nextBankOffset[currentBank], currentOffset + bytesToCopy);

                dataOffset += bytesToCopy;
                currentBank++;
                currentOffset = 0;  // Next bank starts at offset 0
            }

            _logger.WriteLine();
        }
    }

    static void ProcessBankFiles(string directory, byte[] cartImage, bool[] bankUsage, List<BankEntry>[] bankEntries)
    {
        _logger!.WriteLine($"Searching for additional bank files in: {directory}");
        var bankFiles = FindBankFiles(directory);

        // Remove bank_00 from the list since we already processed it
        bankFiles.Remove(0);

        if (bankFiles.Count > 0)
        {
            _logger.WriteLine($"Found {bankFiles.Count} additional bank file(s)");
            _logger.WriteLine();

            foreach (var kvp in bankFiles.OrderBy(x => x.Key))
            {
                int bankNum = kvp.Key;
                string bankFilePath = kvp.Value;

                // Check for collision with XEX data
                if (bankUsage[bankNum])
                {
                    _logger.WriteLine($"Error: Bank {bankNum:X2} collision!");
                    _logger.WriteLine($"  Bank {bankNum:X2} is already occupied");
                    _logger.WriteLine($"  Cannot load: {Path.GetFileName(bankFilePath)}");
                    Environment.Exit(1);
                }

                // Load bank file
                _logger.WriteLine($"Loading bank {bankNum:X2}: {Path.GetFileName(bankFilePath)}");
                byte[] bankData = LoadBankFile(bankFilePath, bankNum);

                int bankOffset = bankNum * BANK_SIZE;
                Array.Copy(bankData, 0, cartImage, bankOffset, BANK_SIZE);
                bankUsage[bankNum] = true;
                bankEntries[bankNum].Add(new BankEntry
                {
                    FileName = Path.GetFileName(bankFilePath),
                    Offset = 0,
                    Length = BANK_SIZE,
                    Source = "auto-scan"
                });
            }
            _logger.WriteLine();
        }
        else
        {
            _logger.WriteLine("No additional bank files found");
        }
    }

    /// <summary>
    /// Report gaps in occupied banks (unused bytes remain as 0xFF from initialization)
    /// </summary>
    static void ReportBankGaps(bool[] bankUsage, List<BankEntry>[] bankEntries)
    {
        int totalGapBytes = 0;
        int banksWithGaps = 0;

        for (int bankNum = 0; bankNum < NUM_BANKS; bankNum++)
        {
            if (!bankUsage[bankNum])
                continue;

            // Calculate used bytes in this bank
            bool[] usedBytes = new bool[BANK_SIZE];
            
            foreach (var entry in bankEntries[bankNum])
            {
                for (int i = 0; i < entry.Length; i++)
                {
                    int bytePos = entry.Offset + i;
                    if (bytePos < BANK_SIZE)
                    {
                        usedBytes[bytePos] = true;
                    }
                }
            }

            // Count unused bytes
            int gapBytes = 0;
            for (int i = 0; i < BANK_SIZE; i++)
            {
                if (!usedBytes[i])
                {
                    gapBytes++;
                }
            }

            if (gapBytes > 0)
            {
                totalGapBytes += gapBytes;
                banksWithGaps++;
                _logger!.WriteLine($"  Bank {bankNum:X2}: {gapBytes} bytes unused (will remain as 0xFF)");
            }
        }

        if (totalGapBytes > 0)
        {
            _logger!.WriteLine($"Total: {totalGapBytes} bytes of gaps across {banksWithGaps} banks (filled with 0xFF)");
        }
        else
        {
            _logger!.WriteLine("  No gaps found - all occupied banks are fully utilized");
        }
        
        // Report completely unused banks
        int unusedBanks = NUM_BANKS - bankUsage.Count(used => used);
        if (unusedBanks > 0)
        {
            _logger!.WriteLine($"  {unusedBanks} banks completely unused (filled with 0xFF)");
        }
    }

    /// <summary>
    /// Calculate checksum of cartridge ROM data
    /// Sums all bytes in the cartridge data
    /// </summary>
    static uint CalculateChecksum(byte[] cartImage)
    {
        uint checksum = 0;
        foreach (byte b in cartImage)
        {
            checksum += b;
        }
        return checksum;
    }

    /// <summary>
    /// Parse bank number from filename format: bank_nn*.bnk
    /// where nn is a 2-character hexadecimal bank number
    /// </summary>
    static int? ParseBankFilename(string filename)
    {
        var match = Regex.Match(filename, @"^bank_([0-9a-fA-F]{2})", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            return Convert.ToInt32(match.Groups[1].Value, 16);
        }
        return null;
    }

    /// <summary>
    /// Find all .bnk files in the specified directory
    /// Returns a dictionary mapping bank numbers to file paths
    /// </summary>
    static Dictionary<int, string> FindBankFiles(string directory)
    {
        var bankFiles = new Dictionary<int, string>();

        foreach (string file in Directory.GetFiles(directory, "*.bnk"))
        {
            string filename = Path.GetFileName(file);
            int? bankNum = ParseBankFilename(filename);

            if (bankNum.HasValue)
            {
                if (bankNum.Value >= NUM_BANKS)
                {
                    _logger!.WriteLine($"Warning: Bank number {bankNum.Value:X2} in '{filename}' exceeds maximum bank number ({NUM_BANKS - 1:X2}), skipping");
                    continue;
                }

                if (bankFiles.ContainsKey(bankNum.Value))
                {
                    _logger!.WriteLine($"Warning: Multiple files for bank {bankNum.Value:X2}, using last found: {filename}");
                }

                bankFiles[bankNum.Value] = file;
            }
            else
            {
                _logger!.WriteLine($"Warning: Skipping '{filename}' - invalid bank filename format");
            }
        }

        return bankFiles;
    }

    /// <summary>
    /// Load a bank file and validate its size
    /// </summary>
    static byte[] LoadBankFile(string filepath, int bankNum)
    {
        byte[] data;
        try
        {
            data = File.ReadAllBytes(filepath);
        }
        catch (Exception ex)
        {
            _logger!.WriteLine($"Error reading file {filepath}: {ex.Message}");
            Environment.Exit(1);
            return Array.Empty<byte>();
        }

        if (data.Length > BANK_SIZE)
        {
            _logger!.WriteLine($"Error: Bank file '{Path.GetFileName(filepath)}' is larger than {BANK_SIZE} bytes ({data.Length} bytes)");
            Environment.Exit(1);
        }

        // Pad with zeros if smaller than bank size
        if (data.Length < BANK_SIZE)
        {
            byte[] paddedData = new byte[BANK_SIZE];
            Array.Copy(data, paddedData, data.Length);
            return paddedData;
        }

        return data;
    }
}

/// <summary>
/// Tracks a file entry within a bank
/// </summary>
class BankEntry
{
    public required string FileName { get; set; }
    public int Offset { get; set; }
    public int Length { get; set; }
    public required string Source { get; set; }
}

/// <summary>
/// Represents a bank manifest file entry
/// </summary>
class ManifestEntry
{
    public int BankNumber { get; set; }
    public required string FilePath { get; set; }
    public int Offset { get; set; }
    public bool OffsetSpecified { get; set; }  // Track if offset was explicitly set
    public int? Length { get; set; }
    public bool AllowSpan { get; set; }
}

/// <summary>
/// Parses and represents a bank manifest file
/// </summary>
class BankManifest
{
    public List<ManifestEntry> Entries { get; set; } = new();

    public static BankManifest Load(string path)
    {
        var manifest = new BankManifest();
        var lines = File.ReadAllLines(path);
        int lineNumber = 0;

        foreach (var line in lines)
        {
            lineNumber++;
            string trimmed = line.Trim();
            
            // Skip empty lines and comments
            if (string.IsNullOrWhiteSpace(trimmed) || trimmed.StartsWith('#'))
                continue;

            // Parse: BANK <hex> <filepath> [offset=<hex>] [length=<hex>] [span=yes]
            // Support quoted filenames for paths with spaces: BANK 03 "my file.xex" span=yes
            var parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            
            if (parts.Length < 3)
            {
                throw new Exception($"Invalid manifest format at line {lineNumber}: {line}");
            }

            if (!parts[0].Equals("BANK", StringComparison.OrdinalIgnoreCase))
            {
                throw new Exception($"Expected 'BANK' keyword at line {lineNumber}: {line}");
            }

            string filePath;
            int nextParamIndex;

            // Check if filename is quoted (for paths with spaces)
            if (parts[2].StartsWith("\""))
            {
                // Collect all parts until we find the closing quote
                var filePathParts = new List<string>();
                bool foundClosingQuote = false;
                
                for (int i = 2; i < parts.Length; i++)
                {
                    filePathParts.Add(parts[i]);
                    
                    if (parts[i].EndsWith("\""))
                    {
                        foundClosingQuote = true;
                        nextParamIndex = i + 1;
                        break;
                    }
                }
                
                if (!foundClosingQuote)
                {
                    throw new Exception($"Unclosed quote in filename at line {lineNumber}: {line}");
                }
                
                // Join the parts and remove the quotes
                filePath = string.Join(" ", filePathParts).Trim('"');
                nextParamIndex = 2 + filePathParts.Count;
            }
            else
            {
                // No quotes, use the part as-is
                filePath = parts[2];
                nextParamIndex = 3;
            }

            var entry = new ManifestEntry
            {
                FilePath = filePath,
                Offset = 0,
                OffsetSpecified = false,
                Length = null,
                AllowSpan = false
            };

            // Parse bank number
            try
            {
                entry.BankNumber = Convert.ToInt32(parts[1], 16);
            }
            catch
            {
                throw new Exception($"Invalid bank number '{parts[1]}' at line {lineNumber}");
            }

            // Parse optional parameters
            for (int i = nextParamIndex; i < parts.Length; i++)
            {
                var param = parts[i];
                if (param.StartsWith("offset=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = param.Substring(7);
                    entry.Offset = ParseHexOrDecimal(value);
                    entry.OffsetSpecified = true;
                }
                else if (param.StartsWith("length=", StringComparison.OrdinalIgnoreCase))
                {
                    string value = param.Substring(7);
                    entry.Length = ParseHexOrDecimal(value);
                }
                else if (param.Equals("span=yes", StringComparison.OrdinalIgnoreCase) || 
                         param.Equals("span=true", StringComparison.OrdinalIgnoreCase))
                {
                    entry.AllowSpan = true;
                }
            }

            manifest.Entries.Add(entry);
        }

        return manifest;
    }

    private static int ParseHexOrDecimal(string value)
    {
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return Convert.ToInt32(value.Substring(2), 16);
        }
        return int.Parse(value);
    }
}

/// <summary>
/// Logger that writes to both console and file
/// </summary>
class Logger : IDisposable
{
    private readonly StreamWriter? _fileWriter;
    private readonly string _logPath;
    private readonly bool _fileLoggingEnabled;

    public Logger(string logPath)
    {
        _logPath = logPath;
        _fileLoggingEnabled = false;

        // Try to open log file with retry logic
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                // Use FileShare.ReadWrite to allow other processes to read the log while we write
                var fileStream = new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
                _fileWriter = new StreamWriter(fileStream, Encoding.UTF8) { AutoFlush = true };
                _fileLoggingEnabled = true;
                break;
            }
            catch (IOException ex) when (attempt < 3)
            {
                // Wait a bit before retrying
                System.Threading.Thread.Sleep(100 * attempt);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Warning: Could not open log file: {ex.Message}");
                Console.WriteLine("Continuing with console-only logging...");
                Console.WriteLine();
                break;
            }
        }
        
        // Write header
        WriteLine($"MatoSimiMaxCartMaker Log");
        WriteLine($"Started: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        if (!_fileLoggingEnabled)
        {
            Console.WriteLine("(File logging disabled - console output only)");
        }
        WriteLine(new string('=', 70));
        WriteLine();
    }

    public void WriteLine(string message = "")
    {
        Console.WriteLine(message);
        
        if (_fileLoggingEnabled && _fileWriter != null)
        {
            try
            {
                _fileWriter.WriteLine(message);
            }
            catch (Exception)
            {
                // Silently ignore file write errors during operation
            }
        }
    }

    public void Dispose()
    {
        WriteLine();
        WriteLine(new string('=', 70));
        WriteLine($"Finished: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        
        if (_fileLoggingEnabled && _fileWriter != null)
        {
            WriteLine($"Log saved to: {_logPath}");
            
            try
            {
                _fileWriter?.Dispose();
            }
            catch (Exception)
            {
                // Ignore disposal errors
            }
        }
    }
}
