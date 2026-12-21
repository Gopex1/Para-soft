/* Menu du site de la corpo (secours si le site ne répond pas ; relu sur le site à chaque lancement) */
window.SITE_MENU = [
 {
  "label": "Opérations",
  "minGrade": null,
  "links": [
   {
    "href": "index.html",
    "text": "Tableau de bord",
    "icon": "<rect x=\"3\" y=\"3\" width=\"7\" height=\"9\" rx=\"1\"/><rect x=\"14\" y=\"3\" width=\"7\" height=\"5\" rx=\"1\"/><rect x=\"14\" y=\"12\" width=\"7\" height=\"9\" rx=\"1\"/><rect x=\"3\" y=\"16\" width=\"7\" height=\"5\" rx=\"1\"/>"
   },
   {
    "href": "calculateur.html",
    "text": "Petites Sorties",
    "icon": "<rect x=\"4\" y=\"2\" width=\"16\" height=\"20\" rx=\"2\"/><path d=\"M8 6h8M16 14v4M16 10h.01M12 10h.01M8 10h.01M12 14h.01M8 14h.01M12 18h.01M8 18h.01\"/>"
   },
   {
    "href": "raids.html",
    "text": "Raids",
    "icon": "<rect x=\"3\" y=\"4\" width=\"18\" height=\"18\" rx=\"2\"/><path d=\"M16 2v4M8 2v4M3 10h18\"/>"
   },
   {
    "href": "coffre.html",
    "text": "Coffre",
    "icon": "<path d=\"M11 21.73a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16V8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73z\"/><path d=\"M12 22V12M3.3 7l7.703 4.734a2 2 0 0 0 1.994 0L20.7 7M7.5 4.27l9 5.15\"/>"
   },
   {
    "href": "minage.html",
    "text": "Tournée de minage",
    "icon": "<path d=\"M14.5 6.5 3 18l3 3L17.5 9.5\"/><path d=\"M12 4c3-1 6-1 9 2-1.5 0-3 .5-4.5 1.5M20 12c1-3 1-6-2-9 0 1.5-.5 3-1.5 4.5\"/>"
   },
   {
    "href": "cassable.html",
    "text": "Cassable ?",
    "icon": "<path d=\"M12 2 4 7v10l8 5 8-5V7z\"/><path d=\"m9 9 3 4-2 3M14 8l-1 5 3 2\"/>"
   },
   {
    "href": "marche.html",
    "text": "Prix du marché",
    "icon": "<path d=\"M22 7l-8.5 8.5-5-5L2 17\"/><path d=\"M16 7h6v6\"/>"
   },
   {
    "href": "routes.html",
    "text": "Routes commerciales",
    "icon": "<circle cx=\"6\" cy=\"19\" r=\"2\"/><circle cx=\"18\" cy=\"5\" r=\"2\"/><path d=\"M12 19h4.5a3.5 3.5 0 0 0 0-7h-9a3.5 3.5 0 0 1 0-7H12\"/>"
   },
   {
    "href": "besoins.html",
    "text": "Contrat corpo",
    "icon": "<path d=\"M9 5H7a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V7a2 2 0 0 0-2-2h-2\"/><rect x=\"9\" y=\"3\" width=\"6\" height=\"4\" rx=\"1\"/><path d=\"m9 14 2 2 4-4\"/>"
   },
   {
    "href": "blueprints.html",
    "text": "Blueprints",
    "icon": "<path d=\"M4 4h16v16H4z\"/><path d=\"M4 9h16M9 4v16M14 14h3M14 17h3\"/>"
   },
   {
    "href": "simulation.html",
    "text": "Simulation DPS",
    "icon": "<circle cx=\"12\" cy=\"12\" r=\"8\"/><circle cx=\"12\" cy=\"12\" r=\"3\"/><path d=\"M12 2v4M12 18v4M2 12h4M18 12h4\"/>"
   },
   {
    "href": "comparateur.html",
    "text": "Comparateur",
    "icon": "<path d=\"M12 3 21 9.5 17.5 20h-11L3 9.5z\"/><path d=\"M12 8l4 3-1.5 5h-5L8 11z\"/>"
   }
  ]
 },
 {
  "label": "Personnel",
  "minGrade": null,
  "links": [
   {
    "href": "profil.html",
    "text": "Mon profil",
    "icon": "<circle cx=\"12\" cy=\"8\" r=\"4\"/><path d=\"M4 21a8 8 0 0 1 16 0\"/>"
   },
   {
    "href": "craft.html",
    "text": "Ma craft list",
    "icon": "<path d=\"M14.7 6.3a4 4 0 0 0 5.3 5.3L21 13l-8 8-3-3 8-8\"/><path d=\"m3 21 6-6\"/><path d=\"m5 13 6 6\"/>"
   },
   {
    "href": "raffinages.html",
    "text": "Mes raffinages",
    "icon": "<path d=\"M9 3h6M10 3v6L4 19a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2L14 9V3\"/><path d=\"M7 15h10\"/>"
   },
   {
    "href": "equipage.html",
    "text": "Équipage",
    "icon": "<path d=\"M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2\"/><circle cx=\"9\" cy=\"7\" r=\"4\"/><path d=\"M23 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75\"/>"
   }
  ]
 },
 {
  "label": "Administration",
  "minGrade": "officier",
  "links": [
   {
    "href": "membres.html",
    "text": "Membres",
    "icon": "<path d=\"M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2\"/><circle cx=\"9\" cy=\"7\" r=\"4\"/><path d=\"M22 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75\"/>"
   },
   {
    "href": "datacenter.html",
    "text": "Data Center",
    "icon": "<ellipse cx=\"12\" cy=\"5\" rx=\"8\" ry=\"3\"/><path d=\"M4 5v6c0 1.7 3.6 3 8 3s8-1.3 8-3V5\"/><path d=\"M4 11v6c0 1.7 3.6 3 8 3s8-1.3 8-3v-6\"/>"
   }
  ]
 }
];
