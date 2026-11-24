using System;

namespace GloveTeleop
{
    public static class LinearAlgebra
    {
        // solves a x = b for a symmetric positive definite n x n matrix, l is scratch space
        public static bool CholeskySolve(double[,] a, double[] b, double[] x, int n, double[,] l)
        {
            for (int j = 0; j < n; j++)
            {
                double sum = a[j, j];
                for (int k = 0; k < j; k++) sum -= l[j, k] * l[j, k];
                if (sum <= 1e-300 || !MathUtil.IsFinite(sum)) return false;
                double ljj = Math.Sqrt(sum);
                l[j, j] = ljj;
                for (int i = j + 1; i < n; i++)
                {
                    double s = a[i, j];
                    for (int k = 0; k < j; k++) s -= l[i, k] * l[j, k];
                    l[i, j] = s / ljj;
                }
            }

            for (int i = 0; i < n; i++)
            {
                double s = b[i];
                for (int k = 0; k < i; k++) s -= l[i, k] * x[k];
                x[i] = s / l[i, i];
            }

            for (int i = n - 1; i >= 0; i--)
            {
                double s = x[i];
                for (int k = i + 1; k < n; k++) s -= l[k, i] * x[k];
                x[i] = s / l[i, i];
            }
            return true;
        }

        // gaussian elimination with partial pivoting, fallback when cholesky refuses
        public static bool GaussSolve(double[,] a, double[] b, double[] x, int n, double[,] work)
        {
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++) work[i, j] = a[i, j];
                x[i] = b[i];
            }

            for (int col = 0; col < n; col++)
            {
                int pivot = col;
                double best = Math.Abs(work[col, col]);
                for (int r = col + 1; r < n; r++)
                {
                    double v = Math.Abs(work[r, col]);
                    if (v > best)
                    {
                        best = v;
                        pivot = r;
                    }
                }
                if (best < 1e-300) return false;
                if (pivot != col)
                {
                    for (int c = 0; c < n; c++)
                    {
                        double t = work[col, c];
                        work[col, c] = work[pivot, c];
                        work[pivot, c] = t;
                    }
                    double tb = x[col];
                    x[col] = x[pivot];
                    x[pivot] = tb;
                }
                for (int r = col + 1; r < n; r++)
                {
                    double f = work[r, col] / work[col, col];
                    if (f == 0) continue;
                    for (int c = col; c < n; c++) work[r, c] -= f * work[col, c];
                    x[r] -= f * x[col];
                }
            }

            for (int i = n - 1; i >= 0; i--)
            {
                double s = x[i];
                for (int c = i + 1; c < n; c++) s -= work[i, c] * x[c];
                x[i] = s / work[i, i];
            }
            return true;
        }
    }
}
