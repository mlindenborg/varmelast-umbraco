// Burger menu for the Varmelast header (VU-35), ported from the Sitecore design's _nav.js.
// The source used jQuery; this is the same behaviour in vanilla JS.
//
// The nav is hidden on narrow screens only when the <html> element carries "js", so without
// JavaScript the links stay visible and the site works - it just has no toggle. This script is
// deferred, so it runs before the first paint and setting the class here is equivalent to the
// inline <head> script that used to do it - which had to go because the live page's head has no
// script element at all (VU-41).
(function () {
    document.documentElement.classList.add('js');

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