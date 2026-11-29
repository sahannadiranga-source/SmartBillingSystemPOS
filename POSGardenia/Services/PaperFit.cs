using System.Windows.Documents;

namespace POSGardenia.Services
{
    // A thermal roll should only be used for what is printed. The page of a slip is made exactly as tall as its lines,
    // so no empty paper is fed after them.
    public static class PaperFit
    {
        private const int Smallest = 20;
        private const int Tallest = 4000;

        // Finds the smallest page height that still holds the whole document on ONE page, sets it, and returns
        // the paginator to print with.
        public static DocumentPaginator Fit(FlowDocument document)
        {
            var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;

            if (paginator is not DynamicDocumentPaginator dynamicPaginator)
                return paginator;

            int low = Smallest;
            int high = Tallest;

            // "fits on one page" only gets truer as the page gets taller, so a binary search finds the height
            while (low < high)
            {
                int middle = (low + high) / 2;
                document.PageHeight = middle;
                dynamicPaginator.ComputePageCount();

                if (dynamicPaginator.PageCount <= 1)
                    high = middle;
                else
                    low = middle + 1;
            }

            document.PageHeight = low;
            dynamicPaginator.ComputePageCount();
            return paginator;
        }
    }
}
