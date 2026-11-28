// Burger menu for the Varmelast header (VU-35), ported from the Sitecore design's _nav.js.
// The source used jQuery; this is the same behaviour in vanilla JS.
//
// The nav is hidden on narrow screens only when the <html> element carries "js" (set by an inline
// script in the layout), so without JavaScript the links stay visible and the site works - it just
// has no toggle.
(function () {
    var header = document.querySelector('.varmelast-header');
    var openButton = document.querySelector('.varmelast-header__toggle');
    var closeButton = document.querySelector('.varmelast-header__close');
    if (!header || !openButton || !closeButton) {
        return;
    }

    function setOpen(open) {
        header.classList.toggle('is-open', open);

        // The source's overlay locks the page behind it.
        document.documentElement.classList.toggle('nav-is-active', open);

        // Only one of the two buttons is in the tab order at a time - the other is display: none.
        openButton.setAttribute('aria-expanded', String(open));
        closeButton.setAttribute('aria-expanded', String(open));

        if (open) {
            closeButton.focus();
        }
    }

    function toggle() {
        setOpen(header.classList.contains('is-open') === false);
    }

    openButton.addEventListener('click', toggle);
    closeButton.addEventListener('click', toggle);

    document.addEventListener('keydown', function (event) {
        if (event.key === 'Escape' && header.classList.contains('is-open')) {
            setOpen(false);
            openButton.focus();
        }
    });
})();