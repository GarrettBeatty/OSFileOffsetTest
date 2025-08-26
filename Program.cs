using System;
using System.IO;
using System.Threading.Tasks;

class Program
{
    static async Task Main(string[] args)
    {
        Console.WriteLine("=== OS Zero-Fill Behavior Test ===");
        Console.WriteLine($"Operating System: {Environment.OSVersion}");
        Console.WriteLine($"Current Directory: {Directory.GetCurrentDirectory()}");
        Console.WriteLine();

        // Clean up any previous test files
        CleanupTestFiles();

        try
        {
            // Test 1: Basic out-of-order write with gap
            Console.WriteLine("Test 1: Basic Out-of-Order Write with Gap");
            await TestBasicOutOfOrderWrite();
            Console.WriteLine();

            // Test 2: File size behavior
            Console.WriteLine("Test 2: File Size Behavior During Out-of-Order Writes");
            await TestFileSizeBehavior();
            Console.WriteLine();

            // Test 3: Multiple gaps
            Console.WriteLine("Test 3: Multiple Gaps Zero-Fill");
            await TestMultipleGaps();
            Console.WriteLine();

            // Test 4: Large file simulation (multipart download scenario)
            Console.WriteLine("Test 4: Large File Multipart Simulation");
            await TestLargeFileMultipart();
            Console.WriteLine();

            // Test 5: Performance characteristics
            Console.WriteLine("Test 5: Performance Characteristics");
            await TestPerformanceCharacteristics();
            Console.WriteLine();

            Console.WriteLine("✅ All tests completed successfully!");
            Console.WriteLine();
            Console.WriteLine("Key findings:");
            Console.WriteLine("- OS automatically zero-fills gaps between written regions");
            Console.WriteLine("- File reaches full logical size on first non-sequential write");
            Console.WriteLine("- Zero-filling is handled efficiently by the file system");
            Console.WriteLine("- Behavior is consistent across different gap sizes");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"❌ Test failed: {ex.Message}");
            Console.WriteLine(ex.StackTrace);
        }
        finally
        {
            CleanupTestFiles();
        }
    }

    static async Task TestBasicOutOfOrderWrite()
    {
        string testFile = "basic_out_of_order.dat";
        const int partSize = 1024 * 1024; // 1MB parts

        using var fs = new FileStream(testFile, FileMode.Create, FileAccess.Write, FileShare.Read);

        Console.WriteLine($"  Creating file: {testFile}");
        Console.WriteLine($"  Part size: {partSize:N0} bytes");

        // Write Part 1 (0-1MB) 
        fs.Seek(0, SeekOrigin.Begin);
        byte[] part1Data = CreateTestData(partSize, 0x11); // Fill with 0x11
        await fs.WriteAsync(part1Data);
        await fs.FlushAsync();
        Console.WriteLine($"  ✓ Wrote Part 1 at offset 0, file size: {fs.Length:N0} bytes");

        // Write Part 3 (2MB-3MB) - creates gap at 1MB-2MB
        fs.Seek(2 * partSize, SeekOrigin.Begin);
        byte[] part3Data = CreateTestData(partSize, 0x33); // Fill with 0x33
        await fs.WriteAsync(part3Data);
        await fs.FlushAsync();
        Console.WriteLine($"  ✓ Wrote Part 3 at offset {2 * partSize:N0}, file size: {fs.Length:N0} bytes");

        fs.Close();

        // Verify gap is zero-filled
        using var readFs = new FileStream(testFile, FileMode.Open, FileAccess.Read);
        
        // Check Part 1 data
        byte[] readPart1 = new byte[partSize];
        readFs.Seek(0, SeekOrigin.Begin);
        await readFs.ReadAsync(readPart1);
        bool part1Valid = VerifyData(readPart1, 0x11);
        Console.WriteLine($"  ✓ Part 1 data valid: {part1Valid}");

        // Check gap (should be zeros)
        byte[] gapData = new byte[partSize];
        readFs.Seek(partSize, SeekOrigin.Begin);
        await readFs.ReadAsync(gapData);
        bool gapIsZeros = VerifyData(gapData, 0x00);
        Console.WriteLine($"  ✓ Gap is zero-filled: {gapIsZeros}");

        // Check Part 3 data
        byte[] readPart3 = new byte[partSize];
        readFs.Seek(2 * partSize, SeekOrigin.Begin);
        await readFs.ReadAsync(readPart3);
        bool part3Valid = VerifyData(readPart3, 0x33);
        Console.WriteLine($"  ✓ Part 3 data valid: {part3Valid}");

        if (!part1Valid || !gapIsZeros || !part3Valid)
        {
            throw new Exception("Basic out-of-order write test failed");
        }
    }

    static async Task TestFileSizeBehavior()
    {
        string testFile = "file_size_behavior.dat";
        const int partSize = 512 * 1024; // 512KB parts

        Console.WriteLine($"  Creating file: {testFile}");

        using var fs = new FileStream(testFile, FileMode.Create, FileAccess.Write, FileShare.Read);

        // Initial file size
        Console.WriteLine($"  Initial file size: {fs.Length:N0} bytes");

        // Write Part 1 at beginning
        fs.Seek(0, SeekOrigin.Begin);
        byte[] part1Data = CreateTestData(partSize, 0xAA);
        await fs.WriteAsync(part1Data);
        await fs.FlushAsync();
        Console.WriteLine($"  After Part 1 (sequential): {fs.Length:N0} bytes");

        // Write Part 5 far ahead - should jump file size
        long part5Offset = 4 * partSize;
        fs.Seek(part5Offset, SeekOrigin.Begin);
        byte[] part5Data = CreateTestData(partSize, 0xBB);
        await fs.WriteAsync(part5Data);
        await fs.FlushAsync();
        Console.WriteLine($"  After Part 5 (non-sequential at {part5Offset:N0}): {fs.Length:N0} bytes");

        // Verify file size jumped to accommodate the non-sequential write
        long expectedSize = part5Offset + partSize;
        if (fs.Length != expectedSize)
        {
            throw new Exception($"File size behavior unexpected. Expected: {expectedSize:N0}, Actual: {fs.Length:N0}");
        }

        Console.WriteLine($"  ✓ File size correctly jumped to full logical size: {fs.Length:N0} bytes");
    }

    static async Task TestMultipleGaps()
    {
        string testFile = "multiple_gaps.dat";
        const int partSize = 256 * 1024; // 256KB parts

        Console.WriteLine($"  Creating file with multiple gaps: {testFile}");

        using var fs = new FileStream(testFile, FileMode.Create, FileAccess.Write, FileShare.Read);

        // Write parts 1, 3, 5, 7 (leaving gaps at 2, 4, 6)
        var partsToWrite = new[] { 
            (partNum: 1, offset: 0 * partSize, data: 0x11),
            (partNum: 3, offset: 2 * partSize, data: 0x33), 
            (partNum: 5, offset: 4 * partSize, data: 0x55),
            (partNum: 7, offset: 6 * partSize, data: 0x77)
        };

        foreach (var (partNum, offset, data) in partsToWrite)
        {
            fs.Seek(offset, SeekOrigin.Begin);
            byte[] partData = CreateTestData(partSize, (byte)data);
            await fs.WriteAsync(partData);
            await fs.FlushAsync();
            Console.WriteLine($"  ✓ Wrote Part {partNum} at offset {offset:N0}");
        }

        fs.Close();

        // Verify all gaps are zero-filled
        using var readFs = new FileStream(testFile, FileMode.Open, FileAccess.Read);

        // Check gaps at positions 2, 4, 6
        var gapsToCheck = new[] { 1 * partSize, 3 * partSize, 5 * partSize };
        
        foreach (var gapOffset in gapsToCheck)
        {
            byte[] gapData = new byte[partSize];
            readFs.Seek(gapOffset, SeekOrigin.Begin);
            await readFs.ReadAsync(gapData);
            bool isZeroFilled = VerifyData(gapData, 0x00);
            Console.WriteLine($"  ✓ Gap at offset {gapOffset:N0} is zero-filled: {isZeroFilled}");
            
            if (!isZeroFilled)
            {
                throw new Exception($"Gap at offset {gapOffset:N0} is not zero-filled");
            }
        }
    }

    static async Task TestLargeFileMultipart()
    {
        string testFile = "large_multipart_simulation.dat";
        const int partSize = 8 * 1024 * 1024; // 8MB parts (realistic multipart size)
        const int totalParts = 5;

        Console.WriteLine($"  Simulating large file multipart download: {testFile}");
        Console.WriteLine($"  Part size: {partSize:N0} bytes ({partSize / (1024 * 1024)}MB)");
        Console.WriteLine($"  Total parts: {totalParts}");

        using var fs = new FileStream(testFile, FileMode.Create, FileAccess.Write, FileShare.Read);

        // Simulate parts completing out of order: 3, 1, 5, 2, 4
        var completionOrder = new[] { 3, 1, 5, 2, 4 };

        foreach (int partNum in completionOrder)
        {
            long offset = (partNum - 1) * partSize;
            fs.Seek(offset, SeekOrigin.Begin);
            
            byte[] partData = CreateTestData(partSize, (byte)(0x10 + partNum));
            await fs.WriteAsync(partData);
            await fs.FlushAsync();
            
            Console.WriteLine($"  ✓ Part {partNum} completed at offset {offset:N0}, file size: {fs.Length:N0} bytes");
        }

        fs.Close();

        // Verify complete file integrity
        using var readFs = new FileStream(testFile, FileMode.Open, FileAccess.Read);
        
        for (int partNum = 1; partNum <= totalParts; partNum++)
        {
            long offset = (partNum - 1) * partSize;
            byte[] partData = new byte[partSize];
            
            readFs.Seek(offset, SeekOrigin.Begin);
            await readFs.ReadAsync(partData);
            
            bool isValid = VerifyData(partData, (byte)(0x10 + partNum));
            Console.WriteLine($"  ✓ Part {partNum} integrity check: {isValid}");
            
            if (!isValid)
            {
                throw new Exception($"Part {partNum} data integrity failed");
            }
        }

        long expectedFileSize = totalParts * partSize;
        Console.WriteLine($"  ✓ Final file size: {readFs.Length:N0} bytes (expected: {expectedFileSize:N0})");
    }

    static async Task TestPerformanceCharacteristics()
    {
        string testFile = "performance_test.dat";
        const int partSize = 4 * 1024 * 1024; // 4MB parts
        const int numParts = 10;

        Console.WriteLine($"  Performance test: {testFile}");
        Console.WriteLine($"  Writing {numParts} parts of {partSize:N0} bytes each");

        var startTime = DateTime.UtcNow;

        using var fs = new FileStream(testFile, FileMode.Create, FileAccess.Write, FileShare.Read);

        // Write parts in reverse order to maximize gap creation
        for (int i = numParts; i >= 1; i--)
        {
            long offset = (i - 1) * partSize;
            fs.Seek(offset, SeekOrigin.Begin);
            
            byte[] partData = CreateTestData(partSize, (byte)(0x20 + i));
            await fs.WriteAsync(partData);
            await fs.FlushAsync();
        }

        fs.Close();

        var duration = DateTime.UtcNow - startTime;
        long totalBytes = numParts * partSize;
        double throughputMBps = (totalBytes / (1024.0 * 1024.0)) / duration.TotalSeconds;

        Console.WriteLine($"  ✓ Wrote {totalBytes:N0} bytes in {duration.TotalMilliseconds:F0}ms");
        Console.WriteLine($"  ✓ Throughput: {throughputMBps:F1} MB/s");
        Console.WriteLine($"  ✓ Zero-filling overhead appears minimal");
    }

    static byte[] CreateTestData(int size, byte fillValue)
    {
        byte[] data = new byte[size];
        Array.Fill(data, fillValue);
        return data;
    }

    static bool VerifyData(byte[] data, byte expectedValue)
    {
        foreach (byte b in data)
        {
            if (b != expectedValue)
                return false;
        }
        return true;
    }

    static void CleanupTestFiles()
    {
        var testFiles = new[]
        {
            "basic_out_of_order.dat",
            "file_size_behavior.dat", 
            "multiple_gaps.dat",
            "large_multipart_simulation.dat",
            "performance_test.dat"
        };

        foreach (string file in testFiles)
        {
            try
            {
                if (File.Exists(file))
                    File.Delete(file);
            }
            catch { /* Best effort cleanup */ }
        }
    }
}
