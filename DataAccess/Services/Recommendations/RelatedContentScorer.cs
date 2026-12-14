namespace DataAccess.Services.Recommendations
{
    /// <summary>
    /// 作品詳細頁的相似作品：不看是誰在讀，只看兩部作品之間的關係。
    /// <code>
    /// score = w1 × 共同觀看 + w2 × 標籤相似度 + w3 × 熱度 + w4 × 品質
    /// </code>
    /// 候選是共同觀看的鄰居與有相同標籤的作品，只取同一種內容（小說對小說、文章對文章）；
    /// 作品本身、同一串續作與同系列的作品不列入（詳細頁的系列區塊已經列出）。
    /// 同一作者最多出現 <see cref="RecommendationSettings.MaxPerAuthor"/> 次。
    /// 相關的候選不夠時，用熱門作品補滿，補上的作品排在相關作品之後。
    /// 共同觀看沿用 <see cref="RecommendationCorpus"/> 的防灌規則（不重複會員、可信度、作者本人不計）。
    /// </summary>
    public sealed class RelatedContentScorer
    {
        /// <summary>
        /// 共同觀看的推薦理由
        /// </summary>
        public const string CollaborativeReason = "讀過這部的人也在看";

        /// <summary>
        /// 熱度的推薦理由
        /// </summary>
        public const string PopularReason = "最近很多人在看";

        /// <summary>
        /// 品質的推薦理由
        /// </summary>
        public const string QualityReason = "讀者讀完率高";

        /// <summary>
        /// 每一項都沒有分數時的推薦理由
        /// </summary>
        public const string FallbackReason = "你可能也會喜歡";

        /// <summary>
        /// 一部作品的相似作品
        /// </summary>
        /// <param name="corpus">整理好的訊號（含設定）</param>
        /// <param name="key">來源作品</param>
        /// <returns>依排名排序的相似作品；來源不在可推薦的內容裡時回傳空集合</returns>
        public IReadOnlyList<ScoredRecommendation> Related(RecommendationCorpus corpus, ContentKey key)
        {
            if (!corpus.Contents.TryGetValue(key, out var source))
            {
                return [];
            }

            var settings = corpus.Settings;
            var excluded = Excluded(corpus, source);
            var collaborative = corpus.NeighborsOf(key)
                .Where(n => n.Other.Type == key.Type)
                .ToDictionary(n => n.Other, n => n.Similarity);

            var relevant = new HashSet<ContentKey>(collaborative.Keys);
            foreach (var feature in corpus.ItemVector(key).Keys)
            {
                relevant.UnionWith(corpus.ItemsWithFeature(feature).Where(k => k.Type == key.Type));
            }

            relevant.ExceptWith(excluded);

            var authorCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var result = Pick(
                corpus,
                relevant.Select(k => Score(corpus, key, k, collaborative.GetValueOrDefault(k))),
                settings.RelatedCount,
                authorCounts,
                picked: []);

            // 沒有標籤、也沒有共同觀看的作品，仍然要有東西可以看：用熱門作品補滿
            if (result.Count < settings.RelatedCount)
            {
                var picked = result.Select(r => r.Content).ToHashSet();
                var popular = corpus.PopularTop
                    .Where(k => k.Type == key.Type && !excluded.Contains(k) && !relevant.Contains(k))
                    .Select(k => Score(corpus, key, k, 0));
                result.AddRange(Pick(corpus, popular, settings.RelatedCount - result.Count, authorCounts, picked));
            }

            return result;
        }

        /// <summary>
        /// 不列入的作品：作品本身、同一串續作、同系列
        /// </summary>
        private static HashSet<ContentKey> Excluded(RecommendationCorpus corpus, ContentItem source)
        {
            var excluded = new HashSet<ContentKey> { source.Key };
            if (corpus.ChainOf(source.Key) is { } entry)
            {
                excluded.UnionWith(entry.Chain);
            }

            if (source.SeriesId is { } seriesId)
            {
                excluded.UnionWith(corpus.Contents.Values
                    .Where(c => c.SeriesId == seriesId && c.Key.Type == source.Key.Type)
                    .Select(c => c.Key));
            }

            return excluded;
        }

        /// <summary>
        /// 評分，並以貢獻最大的一項當作推薦理由
        /// </summary>
        private static ScoredRecommendation Score(RecommendationCorpus corpus, ContentKey source, ContentKey key, double collaborative)
        {
            var settings = corpus.Settings;
            var (contentSimilarity, topFeature) = ContentSimilarity(corpus, source, key);
            var parts = new List<(double Value, string Reason)>
            {
                (settings.RelatedCollaborativeWeight * collaborative, CollaborativeReason),
                (settings.RelatedContentWeight * contentSimilarity, ContentReason(corpus, topFeature)),
                (settings.RelatedPopularityWeight * corpus.NormalizedPopularity(key), PopularReason),
                (settings.RelatedQualityWeight * corpus.QualityOf(key), QualityReason),
            };

            // 第一個最大值當理由，順序固定，結果可重現
            var reason = parts
                .Where(p => p.Reason.Length > 0 && p.Value > 0)
                .DefaultIfEmpty((0, FallbackReason))
                .Aggregate((best, next) => next.Value > best.Value ? next : best)
                .Reason;

            return new ScoredRecommendation(key, Math.Round(parts.Sum(p => p.Value), 6), reason);
        }

        /// <summary>
        /// 標籤相似度：兩部作品向量的內積（都是單位向量，結果在 0～1），以及貢獻最大的標籤
        /// </summary>
        private static (double Similarity, int? TopFeature) ContentSimilarity(RecommendationCorpus corpus, ContentKey source, ContentKey key)
        {
            var target = corpus.ItemVector(key);
            var similarity = 0.0;
            int? topFeature = null;
            var topValue = 0.0;

            foreach (var (feature, weight) in corpus.ItemVector(source).OrderBy(f => f.Key))
            {
                if (!target.TryGetValue(feature, out var other))
                {
                    continue;
                }

                var value = weight * other;
                similarity += value;
                if (value > topValue)
                {
                    topValue = value;
                    topFeature = feature;
                }
            }

            return (Math.Clamp(similarity, 0, 1), topFeature);
        }

        /// <summary>
        /// 標籤相似度的推薦理由：分類寫「同樣是 X 類作品」，一般標籤寫「同樣有 #X」
        /// </summary>
        private static string ContentReason(RecommendationCorpus corpus, int? feature)
        {
            if (feature is not { } f || !corpus.Input.TagNames.TryGetValue(f, out var name))
            {
                return string.Empty;
            }

            return corpus.IsCategory(f) ? $"同樣是{name}類作品" : $"同樣有 #{name}";
        }

        /// <summary>
        /// 依分數由高到低挑選（同分依 ID），同一作者不超過上限
        /// </summary>
        private static List<ScoredRecommendation> Pick(
            RecommendationCorpus corpus,
            IEnumerable<ScoredRecommendation> candidates,
            int count,
            Dictionary<string, int> authorCounts,
            HashSet<ContentKey> picked)
        {
            var result = new List<ScoredRecommendation>();
            if (count <= 0)
            {
                return result;
            }

            foreach (var candidate in candidates.OrderByDescending(c => c.Score).ThenBy(c => c.Content))
            {
                if (picked.Contains(candidate.Content))
                {
                    continue;
                }

                var author = corpus.Contents[candidate.Content].AuthorId;
                var used = authorCounts.GetValueOrDefault(author);
                if (used >= corpus.Settings.MaxPerAuthor)
                {
                    continue;
                }

                authorCounts[author] = used + 1;
                result.Add(candidate);
                if (result.Count >= count)
                {
                    break;
                }
            }

            return result;
        }
    }
}
