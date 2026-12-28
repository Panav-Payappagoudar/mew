namespace Browser.Core.ReaderMode;

public static class ArticleExtractorScript
{
    public const string Script =
        """
        (() => {
            const getMeta = (names) => {
                for (const name of names) {
                    const el = document.querySelector(`meta[name="${name}"], meta[property="${name}"]`);
                    if (el && el.content && el.content.trim()) return el.content.trim();
                }
                return '';
            };

            const isHidden = (el) => {
                if (!el || el.nodeType !== 1) return false;
                if (el.hidden || el.getAttribute('aria-hidden') === 'true') return true;
                const style = window.getComputedStyle(el);
                return style.display === 'none' || style.visibility === 'hidden';
            };

            const scoreContainer = (el) => {
                if (!el || isHidden(el)) return -1;
                const paragraphs = el.querySelectorAll('p');
                let score = 0;
                for (const p of paragraphs) {
                    const txt = (p.innerText || '').trim();
                    if (txt.length >= 40) score += Math.min(txt.length, 600);
                }
                const links = el.querySelectorAll('a');
                let linkLen = 0;
                for (const a of links) linkLen += (a.innerText || '').trim().length;
                const totalLen = Math.max(1, (el.innerText || '').trim().length);
                const linkDensity = linkLen / totalLen;
                if (linkDensity > 0.45) score *= 0.3;
                if (el.tagName === 'ARTICLE') score *= 1.35;
                if (el.tagName === 'MAIN') score *= 1.2;
                return score;
            };

            const candidates = Array.from(document.querySelectorAll('article, main, [role="main"], .post-content, .article-body, .entry-content, #mw-content-text, body > div, body'));
            let best = document.body;
            let bestScore = -1;
            for (const c of candidates) {
                const s = scoreContainer(c);
                if (s > bestScore) {
                    bestScore = s;
                    best = c;
                }
            }

            const excludedTags = new Set(['SCRIPT', 'STYLE', 'NOSCRIPT', 'NAV', 'ASIDE', 'FOOTER', 'HEADER', 'FORM', 'BUTTON', 'SVG', 'IFRAME']);
            const blocks = [];
            const seenText = new Set();

            const walk = (node) => {
                if (!node || node.nodeType !== 1) return;
                if (excludedTags.has(node.tagName) || isHidden(node)) return;
                const cls = (node.className && typeof node.className === 'string') ? node.className.toLowerCase() : '';
                if (/(sidebar|comment|share|social|related|newsletter|promo|advert|ad-slot|cookie|banner)/.test(cls)) return;

                const tag = node.tagName;
                if (/^H[1-4]$/.test(tag)) {
                    const text = (node.innerText || '').trim();
                    if (text.length > 0 && !seenText.has(text)) {
                        seenText.add(text);
                        blocks.push({ type: tag.toLowerCase(), text });
                    }
                    return;
                }
                if (tag === 'P' || tag === 'BLOCKQUOTE') {
                    const text = (node.innerText || '').trim();
                    if (text.length >= 20 && !seenText.has(text)) {
                        seenText.add(text);
                        blocks.push({ type: tag.toLowerCase(), text });
                    }
                    return;
                }
                if (tag === 'PRE') {
                    const text = (node.innerText || '').trim();
                    if (text.length > 0) {
                        blocks.push({ type: 'pre', text });
                    }
                    return;
                }
                if (tag === 'UL' || tag === 'OL') {
                    const items = Array.from(node.children)
                        .filter(li => li.tagName === 'LI')
                        .map(li => (li.innerText || '').trim())
                        .filter(t => t.length > 0);
                    if (items.length > 0) {
                        blocks.push({ type: tag.toLowerCase(), items });
                    }
                    return;
                }
                if (tag === 'IMG') {
                    const src = node.currentSrc || node.getAttribute('src') || '';
                    const w = node.naturalWidth || parseInt(node.getAttribute('width') || '0', 10);
                    if (src && (w === 0 || w >= 120)) {
                        blocks.push({ type: 'img', src, alt: (node.getAttribute('alt') || '').trim() });
                    }
                    return;
                }

                for (const child of node.children) walk(child);
            };

            walk(best);

            const h1 = document.querySelector('h1');
            const title = getMeta(['og:title', 'twitter:title']) || (h1 ? (h1.innerText || '').trim() : '') || document.title || 'Article';
            const byline = getMeta(['author', 'article:author']);
            const siteName = getMeta(['og:site_name']) || location.hostname;

            return JSON.stringify({
                title,
                byline,
                siteName,
                url: location.href,
                blocks
            });
        })();
        """;
}
