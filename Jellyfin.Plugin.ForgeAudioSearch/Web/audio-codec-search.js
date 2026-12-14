/* Forge Audio Search — Audio Codec Search page logic.
 * Runs inside the Jellyfin web shell (injected by Plugin Pages); all API
 * access goes through the host client's ApiClient (authenticated session,
 * no tokens in page code). Untrusted metadata is never rendered as HTML. */
(function () {
    'use strict';

    var PLUGIN_BASE = 'ForgeAudioSearch';
    var PAGE_SIZE = 50;
    var state = {
        codecs: [],          // selected codec keys
        allCodecs: [],       // catalog
        allCodecsLoaded: false,
        startIndex: 0,
        total: 0,
        loading: false,
        currentUser: null
    };

    function api() {
        return window.parent && window.parent.ApiClient;
    }

    function el(id) {
        return document.getElementById(id);
    }

    function text(node, value) {
        node.textContent = value; // never innerHTML with API data
    }

    function request(path) {
        var client = api();
        if (!client) {
            return Promise.reject(new Error('Jellyfin API client unavailable'));
        }
        return client.ajax({
            type: 'GET',
            url: client.getUrl('/' + PLUGIN_BASE + '/' + path),
            dataType: 'json'
        });
    }

    function fmtCount(n) {
        return n.toLocaleString ? n.toLocaleString() : String(n);
    }

    /* ---------- admin panel ---------- */

    function renderAdmin(summary) {
        var admin = el('fac-admin');
        var status = el('fac-admin-status');
        if (!state.currentUser || !state.currentUser.Policy || !state.currentUser.Policy.IsAdministrator) {
            admin.hidden = true;
            return;
        }
        admin.hidden = false;
        var msg;
        if (summary.Status === 'Running' && summary.TotalItemCount > 0 && summary.ProcessedItemCount != null) {
            msg = 'Indexing ' + fmtCount(summary.ProcessedItemCount) + ' / ' + fmtCount(summary.TotalItemCount) + ' items…';
        } else {
            msg = 'Index: ' + summary.Status;
            if (summary.LastScanCompletedUtc) {
                msg += ' · last scan ' + new Date(summary.LastScanCompletedUtc).toLocaleString();
            }
        }
        text(status, msg);

        var btn = el('fac-reindex');
        btn.disabled = summary.Status === 'Running';
        btn.onclick = function () {
            btn.disabled = true;
            var client = api();
            client.ajax({
                type: 'POST',
                url: client.getUrl('/' + PLUGIN_BASE + '/Reindex')
            }).then(function () {
                refreshStatus();
            }).catch(function (err) {
                text(status, 'Rebuild failed: ' + (err && err.statusText ? err.statusText : 'unknown error'));
                btn.disabled = false;
            });
        };
    }

    var statusPollTimer = null;

    function renderIndexBanner(summary) {
        var banner = el('fac-status');
        var progress = el('fac-progress');
        var fill = el('fac-progress-fill');
        var label = el('fac-progress-label');

        if (summary.Status === 'Running') {
            banner.hidden = false;
            text(banner, '⏳ Index is being built — results may be incomplete');

            if (summary.TotalItemCount > 0 && summary.ProcessedItemCount != null) {
                var pct = Math.min(100, Math.round((summary.ProcessedItemCount / summary.TotalItemCount) * 100));
                progress.hidden = false;
                fill.style.width = pct + '%';
                text(label, 'Building index — ' + fmtCount(summary.ProcessedItemCount) +
                    ' / ' + fmtCount(summary.TotalItemCount) + ' items (' + pct + '%)');
            } else {
                progress.hidden = false;
                fill.style.width = '5%';
                text(label, 'Building index — discovering items…');
            }
        } else if (summary.Status === 'Incomplete' || summary.Status === 'Failed') {
            banner.hidden = false;
            text(banner, '⚠️ Index incomplete — consider a rebuild (admin)');
            progress.hidden = true;
        } else {
            banner.hidden = true;
            progress.hidden = true;
        }
    }

    function refreshStatus() {
        return request('IndexStatus').then(function (summary) {
            renderIndexBanner(summary);
            renderAdmin(summary);

            // While a scan runs, poll for live progress; when it finishes,
            // refresh the codec counts (they are stale mid-scan).
            if (summary.Status === 'Running') {
                if (statusPollTimer === null) {
                    statusPollTimer = setInterval(function () { refreshStatus(); }, 3000);
                }
            } else if (statusPollTimer !== null) {
                clearInterval(statusPollTimer);
                statusPollTimer = null;
                if (state.allCodecsLoaded) {
                    loadCodecs();
                }
            }

            return summary;
        }).catch(function () {
            el('fac-status').hidden = false;
            text(el('fac-status'), '⚠️ Index status unavailable');
        });
    }

    /* ---------- codec chips ---------- */

    function renderCodecs(items) {
        var container = el('fac-codecs');
        container.textContent = '';
        if (!items || !items.length) {
            var span = document.createElement('span');
            span.className = 'fac-muted';
            text(span, 'No codecs discovered yet — the index may still be building.');
            container.appendChild(span);
            return;
        }

        items.forEach(function (c) {
            var chip = document.createElement('button');
            chip.type = 'button';
            chip.className = 'fac-chip';
            chip.setAttribute('aria-pressed', 'false');
            chip.dataset.codec = c.Key;

            var label = document.createElement('span');
            text(label, c.DisplayName);
            var count = document.createElement('span');
            count.className = 'fac-count';
            text(count, fmtCount(c.Count));

            chip.appendChild(label);
            chip.appendChild(count);
            chip.onclick = function () {
                var selected = chip.getAttribute('aria-pressed') === 'true';
                chip.setAttribute('aria-pressed', selected ? 'false' : 'true');
                if (selected) {
                    state.codecs = state.codecs.filter(function (k) { return k !== c.Key; });
                } else {
                    state.codecs.push(c.Key);
                }
                resetAndSearch();
            };
            container.appendChild(chip);
        });
    }

    function loadCodecs() {
        return request('Codecs').then(function (catalog) {
            state.allCodecs = catalog.Items || [];
            state.allCodecsLoaded = true;
            renderCodecs(state.allCodecs);
            return catalog;
        }).catch(function (err) {
            var container = el('fac-codecs');
            container.textContent = '';
            var span = document.createElement('span');
            span.className = 'fac-error fac-muted';
            text(span, 'Could not load the codec catalog (' + (err && err.status ? err.status : 'error') + ').');
            container.appendChild(span);
        });
    }

    /* ---------- results ---------- */

    function clearResults() {
        el('fac-grid').textContent = '';
        state.startIndex = 0;
        state.total = 0;
    }

    function showEmpty(message, isError) {
        var empty = el('fac-empty');
        empty.hidden = false;
        empty.textContent = '';
        if (isError) {
            var err = document.createElement('div');
            err.className = 'fac-error';
            text(err, message);
            empty.appendChild(err);
        } else {
            text(empty, message);
        }
    }

    function posterUrl(itemId) {
        var client = api();
        try {
            return client.getScaledImageUrl(itemId, { type: 'Primary', maxWidth: 320 });
        } catch (e) {
            return null;
        }
    }

    function appendResults(items) {
        var grid = el('fac-grid');
        items.forEach(function (item) {
            var card = document.createElement('a');
            card.className = 'fac-card';
            card.href = '#/details?id=' + encodeURIComponent(item.ItemId);
            card.onclick = function (ev) {
                ev.preventDefault();
                window.parent.location.hash = '#/details?id=' + encodeURIComponent(item.ItemId);
            };

            var poster = document.createElement('div');
            poster.className = 'fac-poster';

            var url = posterUrl(item.ItemId);
            if (url) {
                var img = document.createElement('img');
                img.loading = 'lazy';
                img.alt = '';
                img.onerror = function () { img.remove(); };
                img.src = url;
                poster.appendChild(img);
            } else {
                var ph = document.createElement('span');
                ph.className = 'fac-placeholder';
                ph.textContent = item.ItemType === 'Series' ? '📺' : '🎬';
                poster.appendChild(ph);
            }

            if (item.ItemType === 'Series' && item.MatchingEpisodeCount != null) {
                var badge = document.createElement('span');
                badge.className = 'fac-epcount';
                text(badge, item.MatchingEpisodeCount + (item.MatchingEpisodeCount === 1 ? ' episode' : ' episodes'));
                poster.appendChild(badge);
            }

            var body = document.createElement('div');
            body.className = 'fac-card-body';

            var title = document.createElement('div');
            title.className = 'fac-card-title';
            text(title, item.Name || '(unknown title)');
            body.appendChild(title);

            var sub = document.createElement('div');
            sub.className = 'fac-card-sub';
            text(sub, item.ItemType === 'Series'
                ? (item.Year ? 'Series · ' + item.Year : 'Series')
                : (item.Year ? String(item.Year) : ''));
            body.appendChild(sub);

            if (item.MatchingTracks && item.MatchingTracks.length) {
                var badges = document.createElement('div');
                badges.className = 'fac-track-badges';
                item.MatchingTracks.slice(0, 3).forEach(function (t) {
                    var b = document.createElement('span');
                    b.className = 'fac-badge';
                    var parts = [t.DisplayName];
                    if (t.SpatialFormat === 'dolby-atmos') { parts.push('Atmos'); }
                    else if (t.SpatialFormat === 'dts-x') { parts.push('DTS:X'); }
                    if (t.Channels) { parts.push(t.Channels === 2 ? '2.0' : (t.Channels === 6 ? '5.1' : (t.Channels === 8 ? '7.1' : t.Channels + 'ch'))); }
                    if (t.Language) { parts.push(t.Language); }
                    text(b, parts.join(' · '));
                    badges.appendChild(b);
                });
                if (item.MatchingTracks.length > 3) {
                    var more = document.createElement('span');
                    more.className = 'fac-badge';
                    text(more, '+' + (item.MatchingTracks.length - 3));
                    badges.appendChild(more);
                }
                body.appendChild(badges);
            }

            card.appendChild(poster);
            card.appendChild(body);
            grid.appendChild(card);
        });
    }

    function buildQuery() {
        var params = new URLSearchParams();
        params.set('codecs', state.codecs.join(','));
        var content = el('fac-content').value;
        params.set('includeItemTypes', content === 'Both' ? 'Movie,Series' : content);
        var term = el('fac-search').value.trim();
        if (term) { params.set('searchTerm', term); }
        var lang = el('fac-language').value.trim();
        if (lang) { params.set('language', lang); }
        var ch = el('fac-channels').value;
        if (ch) { params.set('channels', ch); }
        params.set('sortBy', el('fac-sort').value);
        params.set('sortOrder', el('fac-sortorder').value);
        params.set('startIndex', String(state.startIndex));
        params.set('limit', String(PAGE_SIZE));
        return params.toString();
    }

    function search(reset) {
        if (!state.codecs.length) {
            clearResults();
            el('fac-results-meta').hidden = true;
            el('fac-more').hidden = true;
            showEmpty('Select one or more codecs to search.');
            return Promise.resolve();
        }

        if (reset) { clearResults(); }
        el('fac-empty').hidden = true;
        state.loading = true;

        return request('Items?' + buildQuery()).then(function (res) {
            state.loading = false;
            state.total = res.TotalRecordCount || 0;
            renderIndexBanner({ Status: res.IndexStatus });
            appendResults(res.Items || []);

            var meta = el('fac-results-meta');
            meta.hidden = false;
            text(el('fac-count'),
                fmtCount(state.total) + ' result' + (state.total === 1 ? '' : 's') +
                ' (showing ' + fmtCount(state.startIndex + (res.Items || []).length) + ')');

            if (state.total === 0) {
                showEmpty('No results match the selected codecs and filters.');
            }

            el('fac-more').hidden = state.startIndex + (res.Items || []).length >= state.total;
        }).catch(function (err) {
            state.loading = false;
            if (err && err.status === 400) {
                showEmpty('The search request was invalid (check filters).', true);
            } else {
                showEmpty('Search failed — the plugin API did not respond.', true);
            }
        });
    }

    function resetAndSearch() {
        state.startIndex = 0;
        el('fac-more').hidden = true;
        if (state.codecs.length) { search(true); }
        else { clearResults(); showEmpty('Select one or more codecs to search.'); }
    }

    function loadMore() {
        state.startIndex += PAGE_SIZE;
        search(false);
    }

    /* ---------- wiring ---------- */

    function debounce(fn, ms) {
        var t;
        return function () {
            clearTimeout(t);
            t = setTimeout(fn, ms);
        };
    }

    function init() {
        if (!api()) {
            showEmpty('This page must be opened from within Jellyfin Web.', true);
            return;
        }

        api().getCurrentUser().then(function (user) {
            state.currentUser = user;
            return Promise.all([refreshStatus(), loadCodecs()]);
        }).then(function () {
            el('fac-content').onchange = resetAndSearch;
            el('fac-sort').onchange = resetAndSearch;
            el('fac-sortorder').onchange = resetAndSearch;
            el('fac-channels').onchange = resetAndSearch;
            el('fac-search').oninput = debounce(resetAndSearch, 350);
            el('fac-language').oninput = debounce(resetAndSearch, 350);
            el('fac-reset').onclick = function () {
                el('fac-search').value = '';
                el('fac-language').value = '';
                el('fac-channels').value = '';
                el('fac-content').value = 'Movie';
                el('fac-sort').value = 'title';
                el('fac-sortorder').value = 'asc';
                state.codecs = [];
                Array.prototype.forEach.call(document.querySelectorAll('.fac-chip'), function (chip) {
                    chip.setAttribute('aria-pressed', 'false');
                });
                resetAndSearch();
            };
            el('fac-more').onclick = loadMore;

            showEmpty('Select one or more codecs to search.');
        }).catch(function () {
            showEmpty('Could not establish the authenticated session.', true);
        });
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', init);
    } else {
        init();
    }
})();
