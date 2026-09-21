using System.Collections.Generic;

namespace BeautyArtists.Models.ViewModels
{
    public class ComposeEmailViewModel
    {
        public string SelectedRecipientId { get; set; }
        public string Subject { get; set; }
        public string Body { get; set; }
        public List<EmailRecipientViewModel> Recipients { get; set; } = new();
    }

    public class EmailRecipientViewModel
    {
        public string Id { get; set; }
        public string FullName { get; set; }
        public string Email { get; set; }
        public string Role { get; set; }
    }
}