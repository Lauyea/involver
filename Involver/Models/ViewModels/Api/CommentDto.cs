using System.Collections.Generic;

namespace Involver.Models.ViewModels.Api
{
    public class CommentDto
    {
        public int CommentID { get; set; }
        public string Content { get; set; }
        public string UpdateTime { get; set; }
        public string FullUpdateTime { get; set; }
        public string ProfileID { get; set; }
        public string UserName { get; set; }
        public string UserImageUrl { get; set; }
        public string InvolverInfo { get; set; }

        /// <summary>
        /// 留言者是作品所屬系列的核心讀者時的標記文字，例如「《北方王國》的核心讀者」（Issue #340）；不是時為 null
        /// </summary>
        public string CoreReaderLabel { get; set; }
        public List<object> Dices { get; set; }

        /// <summary>
        /// 這則留言擲過骰（指令骰或介面擲骰）；擲過骰的留言不能編輯
        /// </summary>
        public bool HasRolledDice { get; set; }
        public int MessagesCount { get; set; }
        public int AgreesCount { get; set; }
        public bool IsAgreedByCurrentUser { get; set; }
        public bool CanEdit { get; set; }
        public bool CanDelete { get; set; }
        public bool CanBlock { get; set; }

        /// <summary>
        /// 所在的作品能不能互動（贊同）；評論本身被封鎖時也不能，前端另外看 <see cref="IsBlocked"/>
        /// </summary>
        public bool CanInteract { get; set; }

        /// <summary>
        /// 目前的使用者能不能在所在的作品發言（回覆、安價）：只有成員能發言的作品，非成員可以贊同但不能回覆（Issue #396）
        /// </summary>
        public bool CanReply { get; set; }
        public bool IsBlocked { get; set; }

        /// <summary>
        /// 開放安價的狀態（Issue #403）；沒有開放安價時為 null
        /// </summary>
        public AnkaSummaryDto Anka { get; set; }

        /// <summary>
        /// 放在這則留言裡的投票（Issue #426）；沒有投票，或留言被封鎖時為 null
        /// </summary>
        public VotingSummaryDto Voting { get; set; }
    }
}