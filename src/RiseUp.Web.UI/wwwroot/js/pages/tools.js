const search = document.querySelector('.tools-search');
const field = search.querySelector('input');
const groups = [...document.querySelectorAll('.tool-groups section')];
function filterTools() {
    const words = field.value.toLowerCase().trim().split(/\s+/);
    for (const group of groups) {
        const heading = group.querySelector('h2').textContent;
        const links = [...group.querySelectorAll('a')];
        for (const link of links) {
            const label = (heading + ' ' + link.textContent).toLowerCase();
            link.hidden = !words.every(word => label.includes(word));
        }
        group.hidden = links.every(link => link.hidden);
    }
    document.querySelector('.tools-empty').hidden = !groups.every(group => group.hidden);
}
search.hidden = false;
field.addEventListener('input', filterTools);
window.addEventListener('pageshow', filterTools);
