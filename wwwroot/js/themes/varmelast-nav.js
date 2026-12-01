// Burger menu for the Varmelast header (VU-35), ported from the Sitecore design's _nav.js.
// The source used jQuery; this is the same behaviour in vanilla JS.
//
// The header's classes are the live site's own - .header, .header__burger/.js-burger,
// .header__x/.js-x - and the open state toggles the compiled stylesheet's .header--is-active,
// so the full-screen overlay and the page lock behind it are that sheet's rules, not ours.
//
// The "js" class is what keeps the mobile links visible when this script has not run: see
// html:not(.js) .header__nav in the theme stylesheet. The script is deferred, so it runs
// before the first paint and setting the class here is equivalent to the inline <head>
// script that used to do it - which had to go because the live page's head has no script
// element at all (VU-41).
(function () {
    document.documentElement.classList.add('js');

    var header = document.querySelector('.header');
    var openButton = document.querySelector('.js-burger');
    var closeButton = document.querySelector('.js-x');
    if (!header || !openButton || !closeButton) {
        return;
    }

    function setOpen(open) {
        header.classList.toggle('header--is-active', open);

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
        setOpen(header.classList.contains('header--is-active') === false);
    }

    openButton.addEventListener('click', toggle);
    closeButton.addEventListener('click', toggle);

    document.addEventListener('keydown', function (event) {
        if (event.key === 'Escape' && header.classList.contains('header--is-active')) {
            setOpen(false);
            openButton.focus();
        }
    });
})();