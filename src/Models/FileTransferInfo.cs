using System;

namespace MyFileAssistant.Models
{
    public class FileTransferInfo
    {
        public string FileName { get; set; } = string.Empty;
        public long FileSize { get; set; }
        public string SourceIP { get; set; } = string.Empty;
        public DateTime TransferTime { get; set; }
        public TransferStatus Status { get; set; }
        public string ErrorMessage { get; set; }
        public TransferDirection Direction { get; set; }
        public string FilePath { get; set; }
        public bool IsFolder { get; set; }
        public int ItemCount { get; set; }

        public string ItemCountText
        {
            get { return IsFolder ? string.Format(" | {0}项", ItemCount) : string.Empty; }
        }
    }

    public enum TransferStatus
    {
        Pending,
        Transferring,
        Completed,
        Failed
    }

    public enum TransferDirection
    {
        Send,
        Receive
    }

    public class TransferProgress
    {
        public string FileName { get; set; }
        public long TotalBytes { get; set; }
        public long TransferredBytes { get; set; }
        public double Percentage { get; set; }
        public bool IsSending { get; set; }

        public TransferProgress(string fileName, long totalBytes, long transferredBytes, bool isSending)
        {
            FileName = fileName;
            TotalBytes = totalBytes;
            TransferredBytes = transferredBytes;
            Percentage = totalBytes > 0 ? (double)transferredBytes / totalBytes * 100 : 0;
            IsSending = isSending;
        }
    }
}
